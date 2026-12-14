package io.github.violetweather.certael.server;

import java.security.MessageDigest;
import java.time.Clock;
import java.util.HexFormat;
import java.util.List;
import java.util.Optional;
import java.util.UUID;

/**
 * Verifies, admits, executes, and atomically commits one action. Blocking by design;
 * run it on virtual threads or your server's worker pool.
 */
public final class ActionHandler {
    private ActionHandler() { }

    public enum Admission { RESERVED, DUPLICATE, REPLAY }

    public sealed interface ActionResult<R> {
        String publicReason();

        record Accepted<R>(R response, long revision, byte[] replayDigest) implements ActionResult<R> {
            public String publicReason() { return "ACCEPTED"; }
        }

        record Rejected<R>(String publicReason) implements ActionResult<R> { }

        record Indeterminate<R>() implements ActionResult<R> {
            public String publicReason() { return "INDETERMINATE"; }
        }
    }

    public record AuthoritativeEvent(UUID eventId, String eventType, int schemaVersion, byte[] payload) { }

    /** Your trusted mutation's output. {@code event} is the primary canonical event. */
    public record Executed<R>(R response, AuthoritativeEvent event, List<AuthoritativeEvent> additionalEvents) {
        public Executed(R response, AuthoritativeEvent event) { this(response, event, List.of()); }
    }

    public interface SessionStore {
        Optional<SessionBinding> find(String sessionId) throws Exception;
    }

    /** Use hex to give the immutable record value equality for the digest. */
    public record ChainHead(long sequence, String digestHex) { }

    /** Atomically compare with expected (empty for absent), reserve the ID and
     * save next. A mismatch returns REPLAY and leaves both records unchanged. */
    public interface AdmissionStore {
        Admission reserve(String sessionId, UUID actionId, Optional<ChainHead> expected, ChainHead next) throws Exception;
    }

    public interface Transaction<S, R> extends AutoCloseable {
        S state();
        long revision();
        void stageEvent(AuthoritativeEvent event) throws Exception;
        void stageResult(UUID actionId, ActionResult<R> result) throws Exception;
        /** Commits state, result, and events together and returns the new revision. */
        long commit() throws Exception;
        void rollback();
        @Override default void close() { }
    }

    public interface TransactionFactory<S, R> {
        Transaction<S, R> begin(SessionBinding binding) throws Exception;
    }

    @FunctionalInterface
    public interface Execute<S, R> {
        Executed<R> apply(EnvelopeVerifier.VerifiedAction action, S state) throws Exception;
    }

    /**
     * Throw from {@code execute} to abort; the transaction rolls back and the result is
     * Indeterminate. Encode business rejections (for example "not enough gold") in R.
     */
    public static <S, R> ActionResult<R> handle(byte[] envelope, String sessionId, SessionStore sessions,
            AdmissionStore admission, TransactionFactory<S, R> transactions, Clock clock, Execute<S, R> execute) {
        SessionBinding binding;
        try {
            Optional<SessionBinding> found = sessions.find(sessionId);
            if (found.isEmpty()) return new ActionResult.Rejected<>("SESSION_NOT_FOUND");
            binding = found.get();
        } catch (Exception exception) {
            return new ActionResult.Indeterminate<>();
        }
        if (!binding.sessionId().equals(sessionId)) return new ActionResult.Rejected<>("INVALID_SESSION_BINDING");
        if (!binding.expiresAt().isAfter(clock.instant())) return new ActionResult.Rejected<>("SESSION_EXPIRED");
        if (!MessageDigest.isEqual(binding.computeDigest(), binding.bindingDigest()))
            return new ActionResult.Rejected<>("INVALID_SESSION_BINDING");
        EnvelopeVerifier.VerifiedAction action;
        try {
            action = EnvelopeVerifier.verify(envelope, binding, ActionEnvelope.MAXIMUM_PAYLOAD_BYTES);
        } catch (EnvelopeException exception) {
            return new ActionResult.Rejected<>("INVALID_ACTION_PROOF");
        }
        if (Long.compareUnsigned(action.sequence(), binding.minimumSequence()) < 0
                || Long.compareUnsigned(action.sequence(), binding.maximumSequence()) > 0)
            return new ActionResult.Rejected<>("SEQUENCE_OUT_OF_RANGE");
        try {
            Optional<ChainHead> expected = Optional.empty();
            if (action.sequence() == binding.minimumSequence()) {
                if (!MessageDigest.isEqual(action.previousActionDigest(), new byte[32]))
                    return new ActionResult.Rejected<>("ACTION_CHAIN_MISMATCH");
            } else {
                expected = Optional.of(new ChainHead(action.sequence() - 1,
                        HexFormat.of().formatHex(action.previousActionDigest())));
            }
            var next = new ChainHead(action.sequence(), HexFormat.of().formatHex(action.signedDigest()));
            Admission reserved = admission.reserve(binding.sessionId(), action.actionId(), expected, next);
            if (reserved == Admission.DUPLICATE) return new ActionResult.Rejected<>("DUPLICATE_ACTION");
            if (reserved == Admission.REPLAY) return new ActionResult.Rejected<>("REPLAY");
            if (reserved != Admission.RESERVED) return new ActionResult.Indeterminate<>();
        } catch (Exception exception) {
            return new ActionResult.Indeterminate<>();
        }
        Transaction<S, R> transaction;
        try {
            transaction = transactions.begin(binding);
        } catch (Exception exception) {
            return new ActionResult.Indeterminate<>();
        }
        try (transaction) {
            Executed<R> executed = execute.apply(action, transaction.state());
            if (executed == null || executed.event() == null || executed.additionalEvents().size() > 255
                    || transaction.revision() == Long.MAX_VALUE) {
                transaction.rollback();
                return new ActionResult.Indeterminate<>();
            }
            long expectedRevision = transaction.revision() + 1;
            var accepted = new ActionResult.Accepted<>(executed.response(), expectedRevision,
                    SessionBinding.replayDigest(action.canonicalEnvelope(), executed.event().payload()));
            transaction.stageEvent(executed.event());
            for (AuthoritativeEvent event : executed.additionalEvents()) transaction.stageEvent(event);
            transaction.stageResult(action.actionId(), accepted);
            if (transaction.commit() != expectedRevision) {
                transaction.rollback();
                return new ActionResult.Indeterminate<>();
            }
            return accepted;
        } catch (Exception exception) {
            transaction.rollback();
            return new ActionResult.Indeterminate<>();
        }
    }
}
