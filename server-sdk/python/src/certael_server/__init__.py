"""Authoritative game-server SDK for Certael.

The client requests; the authoritative server decides and commits. This package
verifies a client's canonical action envelope against the server-owned session
binding, enforces sequence and admission rules, and runs your trusted mutation
inside your transaction so the result and its events commit together.
"""

from .binding import SessionBinding, replay_digest, session_binding_digest
from .client import ApiError, CertaelApiClient
from .envelope import (
    MAXIMUM_PAYLOAD_BYTES,
    ActionEnvelope,
    EnvelopeError,
    VerifiedAction,
    decode_envelope,
    verify_envelope,
)
from .handler import (
    Accepted,
    ActionResult,
    Admission,
    ChainHead,
    AuthoritativeEvent,
    Executed,
    Indeterminate,
    Rejected,
    handle_action,
)

__all__ = [
    "MAXIMUM_PAYLOAD_BYTES",
    "Accepted",
    "ActionEnvelope",
    "ActionResult",
    "Admission",
    "ChainHead",
    "ApiError",
    "AuthoritativeEvent",
    "CertaelApiClient",
    "EnvelopeError",
    "Executed",
    "Indeterminate",
    "Rejected",
    "SessionBinding",
    "VerifiedAction",
    "decode_envelope",
    "handle_action",
    "replay_digest",
    "session_binding_digest",
    "verify_envelope",
]
