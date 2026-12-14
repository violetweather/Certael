package io.github.violetweather.certael.server;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.Signature;
import java.time.Clock;
import java.time.Instant;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.HexFormat;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import java.util.UUID;
import org.junit.jupiter.api.Test;

class EnvelopeTest {
    private static final HexFormat HEX = HexFormat.of();

    private static ActionEnvelope vector(byte[] bindingDigest, byte[] proof) {
        return new ActionEnvelope(1, 0, "session", 9, HEX.parseHex("00112233445566778899aabbccddeeff"),
                "inventory.craft", "example.Craft.v1", 1, bindingDigest, 123456, new byte[] {1, 2, 3},
                new byte[32], proof);
    }

    private static byte[] sevens() {
        byte[] value = new byte[32];
        Arrays.fill(value, (byte) 7);
        return value;
    }

    @Test
    void matchesTheRustGoldenVector() throws Exception {
        Map<String, String> expected = new HashMap<>();
        for (String line : Files.readAllLines(Path.of("../../protocol/vectors/action-envelope-v1.txt"))) {
            if (line.isBlank()) continue;
            String[] parts = line.trim().split("=", 2);
            expected.put(parts[0], parts[1]);
        }
        ActionEnvelope envelope = vector(sevens(), new byte[64]);
        assertEquals(expected.get("signed"), HEX.formatHex(envelope.signedBytes()));
        assertEquals(expected.get("envelope"), HEX.formatHex(envelope.encode()));
        assertEquals(9, ActionEnvelope.decode(envelope.encode()).sequence());
    }

    @Test
    void rejectsNonCanonicalInput() {
        byte[] encoded = vector(sevens(), new byte[64]).encode();
        byte[] trailing = Arrays.copyOf(encoded, encoded.length + 2);
        trailing[encoded.length] = 0x70;
        trailing[encoded.length + 1] = 0x01;
        assertThrows(EnvelopeException.class, () -> ActionEnvelope.decode(trailing));
        byte[] padded = new byte[encoded.length + 1];
        padded[0] = 0x08;
        padded[1] = (byte) 0x81;
        padded[2] = 0x00;
        System.arraycopy(encoded, 2, padded, 3, encoded.length - 2);
        assertThrows(EnvelopeException.class, () -> ActionEnvelope.decode(padded));
    }

    private record Fixture(SessionBinding binding, byte[] envelope) { }

    private static Fixture signed() throws Exception { return signed(9); }

    private static Fixture signed(long initial) throws Exception {
        KeyPair pair = KeyPairGenerator.getInstance("Ed25519").generateKeyPair();
        byte[] encodedPublic = pair.getPublic().getEncoded();
        byte[] raw = Arrays.copyOfRange(encodedPublic, encodedPublic.length - 32, encodedPublic.length);
        var unsigned = new SessionBinding("studio", "arena", "production", "session", "player-1", "server-1",
                "match-1", "build-1", "competitive", "ticket-1", new byte[32], raw, 1, 1, initial, 1000,
                Instant.now().plusSeconds(3600));
        var binding = new SessionBinding(unsigned.tenantId(), unsigned.gameId(), unsigned.environmentId(),
                unsigned.sessionId(), unsigned.playerSubject(), unsigned.serverId(), unsigned.matchId(),
                unsigned.buildId(), unsigned.protectionProfileId(), unsigned.signingKeyId(),
                unsigned.computeDigest(), raw, 1, 1, initial, 1000, unsigned.expiresAt());
        ActionEnvelope draft = vector(binding.bindingDigest(), new byte[64]);
        Signature signer = Signature.getInstance("Ed25519");
        signer.initSign(pair.getPrivate());
        signer.update("certael.action.v1\0".getBytes(StandardCharsets.US_ASCII));
        signer.update(draft.signedBytes());
        ActionEnvelope envelope = vector(binding.bindingDigest(), signer.sign());
        return new Fixture(binding, envelope.encode());
    }

    @Test
    void verifiesAndRejectsTampering() throws Exception {
        Fixture fixture = signed();
        var action = EnvelopeVerifier.verify(fixture.envelope(), fixture.binding(), ActionEnvelope.MAXIMUM_PAYLOAD_BYTES);
        assertEquals(UUID.fromString("00112233-4455-6677-8899-aabbccddeeff"), action.actionId());
        assertArrayEquals(new byte[] {1, 2, 3}, action.payload());
        byte[] tampered = fixture.envelope().clone();
        tampered[tampered.length - 1] ^= 1;
        assertThrows(EnvelopeException.class,
                () -> EnvelopeVerifier.verify(tampered, fixture.binding(), ActionEnvelope.MAXIMUM_PAYLOAD_BYTES));
    }

    @Test
    void handlesOnceAndRejectsDuplicates() throws Exception {
        Fixture fixture = signed();
        Set<String> seen = new HashSet<>();
        Map<String, ActionHandler.ChainHead> heads = new HashMap<>();
        ActionHandler.AdmissionStore admission = (session, actionId, expected, next) -> {
            String key = session + "/" + actionId;
            if (seen.contains(key)) return ActionHandler.Admission.DUPLICATE;
            if (!Optional.ofNullable(heads.get(session)).equals(expected)) return ActionHandler.Admission.REPLAY;
            heads.put(session, next);
            seen.add(key);
            return ActionHandler.Admission.RESERVED;
        };
        ActionHandler.TransactionFactory<Integer, Integer> transactions = binding -> new ActionHandler.Transaction<>() {
            public Integer state() { return 41; }
            public long revision() { return 4; }
            public void stageEvent(ActionHandler.AuthoritativeEvent event) { }
            public void stageResult(UUID actionId, ActionHandler.ActionResult<Integer> result) { }
            public long commit() { return 5; }
            public void rollback() { }
        };
        ActionHandler.Execute<Integer, Integer> execute = (action, state) -> new ActionHandler.Executed<>(state + 1,
                new ActionHandler.AuthoritativeEvent(UUID.randomUUID(), "inventory.crafted", 1, action.payload()));
        Fixture gap = signed(1);
        var missing = ActionHandler.handle(gap.envelope(), "session", id -> Optional.of(gap.binding()),
                admission, transactions, Clock.systemUTC(), execute);
        assertEquals("REPLAY", missing.publicReason());
        assertEquals(0, heads.size());
        var first = ActionHandler.handle(fixture.envelope(), "session", id -> Optional.of(fixture.binding()),
                admission, transactions, Clock.systemUTC(), execute);
        if (!(first instanceof ActionHandler.ActionResult.Accepted<Integer> accepted))
            throw new AssertionError("Expected an accepted result, got " + first.publicReason());
        assertEquals(42, accepted.response());
        var second = ActionHandler.handle(fixture.envelope(), "session", id -> Optional.of(fixture.binding()),
                admission, transactions, Clock.systemUTC(), execute);
        assertEquals("DUPLICATE_ACTION", second.publicReason());
    }
}
