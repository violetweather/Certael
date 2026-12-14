from __future__ import annotations

import hashlib
import struct
from dataclasses import dataclass
from datetime import datetime


@dataclass(frozen=True)
class SessionBinding:
    """Server-owned session binding loaded from your session store.

    Never accept any of these fields from a client.
    """

    tenant_id: str
    game_id: str
    environment_id: str
    session_id: str
    player_subject: str
    server_id: str
    match_id: str
    build_id: str
    protection_profile_id: str
    signing_key_id: str
    binding_digest: bytes
    ephemeral_public_key: bytes
    protocol_minimum: int
    protocol_maximum: int
    minimum_sequence: int
    maximum_sequence: int
    expires_at: datetime


def session_binding_digest(binding: SessionBinding) -> bytes:
    """SHA-256 over each identity field as a big-endian u64 length plus UTF-8 bytes,
    then the protocol range as two big-endian u32 values. Matches every other
    Certael SDK byte for byte."""
    digest = hashlib.sha256()
    for value in (
        binding.session_id,
        binding.tenant_id,
        binding.game_id,
        binding.environment_id,
        binding.player_subject,
        binding.match_id,
        binding.server_id,
        binding.build_id,
        binding.protection_profile_id,
        binding.signing_key_id,
    ):
        encoded = value.encode("utf-8")
        digest.update(struct.pack(">Q", len(encoded)))
        digest.update(encoded)
    digest.update(struct.pack(">II", binding.protocol_minimum, binding.protocol_maximum))
    return digest.digest()


def replay_digest(*parts: bytes) -> bytes:
    """SHA-256 over each part as a big-endian u32 length plus bytes."""
    digest = hashlib.sha256()
    for part in parts:
        digest.update(struct.pack(">I", len(part)))
        digest.update(part)
    return digest.digest()
