import asyncio
import uuid
from dataclasses import replace
from datetime import datetime, timedelta, timezone
from pathlib import Path

import pytest
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey
from cryptography.hazmat.primitives.serialization import Encoding, PublicFormat

from certael_server import (
    Accepted,
    ActionEnvelope,
    Admission,
    ChainHead,
    AuthoritativeEvent,
    EnvelopeError,
    Executed,
    Rejected,
    SessionBinding,
    decode_envelope,
    handle_action,
    session_binding_digest,
    verify_envelope,
)

VECTOR = Path(__file__).resolve().parents[3] / "protocol" / "vectors" / "action-envelope-v1.txt"


def vector(binding_digest: bytes = bytes([7] * 32), proof: bytes = bytes(64)) -> ActionEnvelope:
    return ActionEnvelope(
        protocol_major=1,
        protocol_minor=0,
        session_id="session",
        sequence=9,
        action_id=bytes.fromhex("00112233445566778899aabbccddeeff"),
        action_type="inventory.craft",
        request_schema="example.Craft.v1",
        schema_version=1,
        session_binding_digest=binding_digest,
        client_monotonic_micros=123456,
        payload=b"\x01\x02\x03",
        previous_action_digest=bytes(32),
        possession_proof=proof,
    )


def test_matches_rust_golden_vector() -> None:
    expected = dict(line.strip().split("=", 1) for line in VECTOR.read_text().splitlines() if line.strip())
    envelope = vector()
    assert envelope.signed_bytes().hex() == expected["signed"]
    assert envelope.encode().hex() == expected["envelope"]
    assert decode_envelope(envelope.encode()).sequence == 9


def test_rejects_non_canonical_input() -> None:
    encoded = vector().encode()
    with pytest.raises(EnvelopeError):
        decode_envelope(encoded + b"\x70\x01")
    with pytest.raises(EnvelopeError):
        decode_envelope(b"\x08\x81\x00" + encoded[2:])


def fixture() -> tuple[SessionBinding, bytes]:
    private = Ed25519PrivateKey.generate()
    public = private.public_key().public_bytes(Encoding.Raw, PublicFormat.Raw)
    unsigned = SessionBinding(
        tenant_id="studio", game_id="arena", environment_id="production", session_id="session",
        player_subject="player-1", server_id="server-1", match_id="match-1", build_id="build-1",
        protection_profile_id="competitive", signing_key_id="ticket-1", binding_digest=bytes(32),
        ephemeral_public_key=public, protocol_minimum=1, protocol_maximum=1, minimum_sequence=9,
        maximum_sequence=1000, expires_at=datetime.now(timezone.utc) + timedelta(hours=1),
    )
    binding = replace(unsigned, binding_digest=session_binding_digest(unsigned))
    draft = vector(binding.binding_digest)
    signature = private.sign(b"certael.action.v1\x00" + draft.signed_bytes())
    return binding, vector(binding.binding_digest, signature).encode()


def test_verifies_and_rejects_tampering() -> None:
    binding, encoded = fixture()
    action = verify_envelope(encoded, binding)
    assert action.action_id == uuid.UUID("00112233-4455-6677-8899-aabbccddeeff")
    tampered = encoded[:-1] + bytes([encoded[-1] ^ 1])
    with pytest.raises(EnvelopeError):
        verify_envelope(tampered, binding)
    with pytest.raises(EnvelopeError):
        verify_envelope(encoded, replace(binding, session_id="other"))


class Sessions:
    def __init__(self, binding: SessionBinding) -> None:
        self.binding = binding

    async def find(self, session_id: str) -> SessionBinding | None:
        return self.binding


class Admissions:
    def __init__(self) -> None:
        self.head: ChainHead | None = None
        self.seen: set[tuple[str, uuid.UUID]] = set()

    async def reserve(self, session_id: str, action_id: uuid.UUID, expected: ChainHead | None, next_head: ChainHead) -> Admission:
        key = (session_id, action_id)
        if key in self.seen:
            return Admission.DUPLICATE
        if self.head != expected:
            return Admission.REPLAY
        self.head = next_head
        self.seen.add(key)
        return Admission.RESERVED


class MemoryTransaction:
    state = 41
    revision = 4

    async def stage_event(self, event: AuthoritativeEvent) -> None:
        return None

    async def stage_result(self, action_id: uuid.UUID, result: Accepted[int]) -> None:
        return None

    async def commit(self) -> int:
        return 5

    async def rollback(self) -> None:
        return None


class Factory:
    async def begin(self, binding: SessionBinding) -> MemoryTransaction:
        return MemoryTransaction()


async def execute(action, state):  # type: ignore[no-untyped-def]
    return Executed(state + 1, AuthoritativeEvent(uuid.uuid4(), "inventory.crafted", 1, action.payload))


def test_handles_once_and_rejects_duplicates() -> None:
    binding, encoded = fixture()
    admission = Admissions()

    async def run() -> None:
        first = await handle_action(encoded, "session", sessions=Sessions(binding), admission=admission,
                                    transactions=Factory(), execute=execute)
        assert isinstance(first, Accepted) and first.response == 42 and first.revision == 5
        second = await handle_action(encoded, "session", sessions=Sessions(binding), admission=admission,
                                     transactions=Factory(), execute=execute)
        assert isinstance(second, Rejected) and second.public_reason == "DUPLICATE_ACTION"

    asyncio.run(run())


def test_admission_requires_exact_predecessor() -> None:
    binding, encoded = fixture()
    sessions = Sessions(replace(binding, minimum_sequence=1))
    for prior in (None, ChainHead(7, bytes(32)), ChainHead(8, bytes([1]) * 32)):
        admission = Admissions()
        admission.head = prior
        outcome = asyncio.run(handle_action(encoded, "session", sessions=sessions, admission=admission,
                                            transactions=Factory(), execute=execute))
        assert isinstance(outcome, Rejected) and outcome.public_reason == "REPLAY"
        assert not admission.seen and admission.head == prior
