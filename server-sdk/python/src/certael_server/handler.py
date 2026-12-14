from __future__ import annotations

import enum
import hmac
import uuid
from collections.abc import Awaitable, Callable, Sequence
from dataclasses import dataclass, field
from datetime import datetime, timezone
from typing import Generic, Protocol, TypeVar, Union

from .binding import SessionBinding, replay_digest, session_binding_digest
from .envelope import MAXIMUM_PAYLOAD_BYTES, EnvelopeError, VerifiedAction, verify_envelope

S = TypeVar("S")
R = TypeVar("R")


class Admission(enum.Enum):
    RESERVED = "reserved"
    DUPLICATE = "duplicate"
    REPLAY = "replay"


@dataclass(frozen=True)
class Accepted(Generic[R]):
    response: R
    revision: int
    replay_digest: bytes
    public_reason: str = "ACCEPTED"


@dataclass(frozen=True)
class Rejected:
    public_reason: str


@dataclass(frozen=True)
class Indeterminate:
    public_reason: str = "INDETERMINATE"


ActionResult = Union[Accepted[R], Rejected, Indeterminate]


@dataclass(frozen=True)
class AuthoritativeEvent:
    event_id: uuid.UUID
    event_type: str
    schema_version: int
    payload: bytes


@dataclass(frozen=True)
class Executed(Generic[R]):
    """Your trusted mutation's output. ``event`` is the primary canonical event."""

    response: R
    event: AuthoritativeEvent
    additional_events: Sequence[AuthoritativeEvent] = field(default_factory=tuple)


class SessionStore(Protocol):
    async def find(self, session_id: str) -> SessionBinding | None: ...


@dataclass(frozen=True)
class ChainHead:
    sequence: int
    digest: bytes


class AdmissionStore(Protocol):
    """Compare the head with expected (None for absent), reserve the action ID
    and save next_head atomically. A mismatch returns REPLAY without changes."""

    async def reserve(self, session_id: str, action_id: uuid.UUID,
                      expected: ChainHead | None, next_head: ChainHead) -> Admission: ...


class Transaction(Protocol[S, R]):
    @property
    def state(self) -> S: ...

    @property
    def revision(self) -> int: ...

    async def stage_event(self, event: AuthoritativeEvent) -> None: ...

    async def stage_result(self, action_id: uuid.UUID, result: Accepted[R]) -> None: ...

    async def commit(self) -> int:
        """Commit state, result, and events together and return the new revision."""
        ...

    async def rollback(self) -> None: ...


class TransactionFactory(Protocol[S, R]):
    async def begin(self, binding: SessionBinding) -> Transaction[S, R]: ...


async def handle_action(
    envelope: bytes,
    session_id: str,
    *,
    sessions: SessionStore,
    admission: AdmissionStore,
    transactions: TransactionFactory[S, R],
    execute: Callable[[VerifiedAction, S], Awaitable[Executed[R]]],
    now: Callable[[], datetime] = lambda: datetime.now(timezone.utc),
    maximum_payload_bytes: int = MAXIMUM_PAYLOAD_BYTES,
) -> Accepted[R] | Rejected | Indeterminate:
    """Verify, admit, execute, and atomically commit one action.

    Raise from ``execute`` to abort; the transaction rolls back and the result is
    ``Indeterminate``. Encode business rejections (for example "not enough gold")
    in your response type instead.
    """
    try:
        binding = await sessions.find(session_id)
    except Exception:
        return Indeterminate()
    if binding is None:
        return Rejected("SESSION_NOT_FOUND")
    if binding.session_id != session_id:
        return Rejected("INVALID_SESSION_BINDING")
    if binding.expires_at <= now():
        return Rejected("SESSION_EXPIRED")
    if not hmac.compare_digest(session_binding_digest(binding), binding.binding_digest):
        return Rejected("INVALID_SESSION_BINDING")
    try:
        action = verify_envelope(envelope, binding, maximum_payload_bytes)
    except EnvelopeError:
        return Rejected("INVALID_ACTION_PROOF")
    if not binding.minimum_sequence <= action.sequence <= binding.maximum_sequence:
        return Rejected("SEQUENCE_OUT_OF_RANGE")
    expected = None
    if action.sequence == binding.minimum_sequence:
        if action.previous_action_digest != bytes(32):
            return Rejected("ACTION_CHAIN_MISMATCH")
    else:
        expected = ChainHead(action.sequence - 1, action.previous_action_digest)
    try:
        reserved = await admission.reserve(binding.session_id, action.action_id, expected,
                                           ChainHead(action.sequence, action.signed_digest))
    except Exception:
        return Indeterminate()
    if reserved is Admission.DUPLICATE:
        return Rejected("DUPLICATE_ACTION")
    if reserved is Admission.REPLAY:
        return Rejected("REPLAY")
    if reserved is not Admission.RESERVED:
        return Indeterminate()
    try:
        transaction = await transactions.begin(binding)
    except Exception:
        return Indeterminate()
    try:
        executed = await execute(action, transaction.state)
        if len(executed.additional_events) > 255:
            raise ValueError("too many authoritative events")
        expected_revision = transaction.revision + 1
        accepted: Accepted[R] = Accepted(
            response=executed.response,
            revision=expected_revision,
            replay_digest=replay_digest(action.canonical_envelope, executed.event.payload),
        )
        await transaction.stage_event(executed.event)
        for event in executed.additional_events:
            await transaction.stage_event(event)
        await transaction.stage_result(action.action_id, accepted)
        if await transaction.commit() != expected_revision:
            raise RuntimeError("unexpected revision")
        return accepted
    except Exception:
        await transaction.rollback()
        return Indeterminate()
