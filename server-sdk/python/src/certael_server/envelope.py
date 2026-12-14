from __future__ import annotations

import hashlib
import uuid
from dataclasses import dataclass

from cryptography.exceptions import InvalidSignature
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PublicKey

from .binding import SessionBinding

PROTOCOL_MAJOR = 1
PROTOCOL_MINOR = 0
MAXIMUM_PAYLOAD_BYTES = 64 * 1024
_MAXIMUM_ENVELOPE = MAXIMUM_PAYLOAD_BYTES + 2048
_MAXIMUM_IDENTIFIER = 128
_DOMAIN = b"certael.action.v1\x00"
_IDENTIFIER_BYTES = frozenset(b"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-")


class EnvelopeError(ValueError):
    """The envelope is malformed, non-canonical, or fails verification."""


@dataclass(frozen=True)
class ActionEnvelope:
    protocol_major: int
    protocol_minor: int
    session_id: str
    sequence: int
    action_id: bytes
    action_type: str
    request_schema: str
    schema_version: int
    session_binding_digest: bytes
    client_monotonic_micros: int
    payload: bytes
    previous_action_digest: bytes
    possession_proof: bytes

    def signed_bytes(self) -> bytes:
        """Fields 1-12: the bytes covered by the possession proof."""
        self._validate(require_proof=False)
        out = bytearray()
        _field_varint(out, 1, self.protocol_major)
        _field_varint(out, 2, self.protocol_minor)
        _field_bytes(out, 3, self.session_id.encode("ascii"))
        _field_varint(out, 4, self.sequence)
        _field_bytes(out, 5, self.action_id)
        _field_bytes(out, 6, self.action_type.encode("ascii"))
        _field_bytes(out, 7, self.request_schema.encode("ascii"))
        _field_varint(out, 8, self.schema_version)
        _field_bytes(out, 9, self.session_binding_digest)
        _field_varint(out, 10, self.client_monotonic_micros)
        _field_bytes(out, 11, self.payload)
        _field_bytes(out, 12, self.previous_action_digest)
        return bytes(out)

    def encode(self) -> bytes:
        self._validate(require_proof=True)
        out = bytearray(self.signed_bytes())
        _field_bytes(out, 13, self.possession_proof)
        return bytes(out)

    def _validate(self, *, require_proof: bool) -> None:
        if (
            self.protocol_major != PROTOCOL_MAJOR
            or not 0 <= self.protocol_minor <= PROTOCOL_MINOR
            or not _identifier(self.session_id)
            or not _identifier(self.action_type)
            or not _identifier(self.request_schema)
            or not 0 < self.schema_version <= 0xFFFFFFFF
            or not 0 <= self.sequence <= 0xFFFFFFFFFFFFFFFF
            or not 0 <= self.client_monotonic_micros <= 0x7FFFFFFFFFFFFFFF
            or len(self.action_id) != 16
            or len(self.session_binding_digest) != 32
            or len(self.previous_action_digest) != 32
            or len(self.payload) > MAXIMUM_PAYLOAD_BYTES
            or (require_proof and len(self.possession_proof) != 64)
        ):
            raise EnvelopeError("envelope fields are invalid")


@dataclass(frozen=True)
class VerifiedAction:
    """A verified, still untrusted request. Validate ``payload`` against
    server-owned state before mutating anything."""

    action_id: uuid.UUID
    sequence: int
    action_type: str
    request_schema: str
    schema_version: int
    protocol_major: int
    client_monotonic_micros: int
    payload: bytes
    previous_action_digest: bytes
    signed_digest: bytes
    canonical_envelope: bytes


def decode_envelope(data: bytes) -> ActionEnvelope:
    """Strictly decode a canonical envelope. Non-canonical encodings are rejected."""
    if not data or len(data) > _MAXIMUM_ENVELOPE:
        raise EnvelopeError("envelope size is invalid")
    decoder = _Decoder(data)
    envelope = ActionEnvelope(
        protocol_major=decoder.uint32(1),
        protocol_minor=decoder.uint32(2),
        session_id=decoder.identifier(3),
        sequence=decoder.varint_field(4),
        action_id=decoder.exact(5, 16),
        action_type=decoder.identifier(6),
        request_schema=decoder.identifier(7),
        schema_version=decoder.uint32(8),
        session_binding_digest=decoder.exact(9, 32),
        client_monotonic_micros=decoder.varint_field(10),
        payload=decoder.bytes_field(11, MAXIMUM_PAYLOAD_BYTES),
        previous_action_digest=decoder.exact(12, 32),
        possession_proof=decoder.bytes_field(13, 64),
    )
    if not decoder.finished():
        raise EnvelopeError("envelope has trailing data")
    if envelope.encode() != data:
        raise EnvelopeError("envelope is not canonical")
    return envelope


def verify_envelope(
    data: bytes, binding: SessionBinding, maximum_payload_bytes: int = MAXIMUM_PAYLOAD_BYTES
) -> VerifiedAction:
    """Strictly decode and verify one canonical action envelope."""
    if (
        binding.protocol_minimum < 1
        or binding.protocol_maximum < binding.protocol_minimum
        or len(binding.binding_digest) != 32
        or len(binding.ephemeral_public_key) != 32
        or not 0 < maximum_payload_bytes <= MAXIMUM_PAYLOAD_BYTES
    ):
        raise EnvelopeError("trusted session binding is invalid")
    if not data or len(data) > maximum_payload_bytes + 2048:
        raise EnvelopeError("envelope size is invalid")
    envelope = decode_envelope(data)
    if (
        envelope.session_id != binding.session_id
        or envelope.session_binding_digest != binding.binding_digest
        or not binding.protocol_minimum <= envelope.protocol_major <= binding.protocol_maximum
        or len(envelope.payload) > maximum_payload_bytes
    ):
        raise EnvelopeError("envelope is bound to another session")
    signed = envelope.signed_bytes()
    try:
        Ed25519PublicKey.from_public_bytes(binding.ephemeral_public_key).verify(
            envelope.possession_proof, _DOMAIN + signed
        )
    except (InvalidSignature, ValueError) as error:
        raise EnvelopeError("possession proof is invalid") from error
    return VerifiedAction(
        action_id=uuid.UUID(bytes=envelope.action_id),
        sequence=envelope.sequence,
        action_type=envelope.action_type,
        request_schema=envelope.request_schema,
        schema_version=envelope.schema_version,
        protocol_major=envelope.protocol_major,
        client_monotonic_micros=envelope.client_monotonic_micros,
        payload=envelope.payload,
        previous_action_digest=envelope.previous_action_digest,
        signed_digest=hashlib.sha256(signed).digest(),
        canonical_envelope=bytes(data),
    )


def _identifier(value: str) -> bool:
    try:
        encoded = value.encode("ascii")
    except UnicodeEncodeError:
        return False
    return 0 < len(encoded) <= _MAXIMUM_IDENTIFIER and all(byte in _IDENTIFIER_BYTES for byte in encoded)


def _varint(out: bytearray, value: int) -> None:
    while value >= 0x80:
        out.append((value & 0x7F) | 0x80)
        value >>= 7
    out.append(value)


def _field_varint(out: bytearray, field: int, value: int) -> None:
    _varint(out, field << 3)
    _varint(out, value)


def _field_bytes(out: bytearray, field: int, value: bytes) -> None:
    _varint(out, (field << 3) | 2)
    _varint(out, len(value))
    out.extend(value)


class _Decoder:
    def __init__(self, data: bytes) -> None:
        self._data = data
        self._offset = 0
        self._last_field = 0

    def finished(self) -> bool:
        return self._offset == len(self._data)

    def _key(self, expected: int, wire: int) -> None:
        key = self._read_varint()
        field = key >> 3
        if field != expected or field <= self._last_field or key & 7 != wire:
            raise EnvelopeError("envelope field order is not canonical")
        self._last_field = field

    def varint_field(self, expected: int) -> int:
        self._key(expected, 0)
        return self._read_varint()

    def uint32(self, expected: int) -> int:
        value = self.varint_field(expected)
        if value > 0xFFFFFFFF:
            raise EnvelopeError("value exceeds u32")
        return value

    def bytes_field(self, expected: int, maximum: int) -> bytes:
        self._key(expected, 2)
        length = self._read_varint()
        end = self._offset + length
        if length > maximum or end > len(self._data):
            raise EnvelopeError("envelope length is invalid")
        value = self._data[self._offset:end]
        self._offset = end
        return bytes(value)

    def exact(self, expected: int, length: int) -> bytes:
        value = self.bytes_field(expected, length)
        if len(value) != length:
            raise EnvelopeError("envelope digest length is invalid")
        return value

    def identifier(self, expected: int) -> str:
        value = self.bytes_field(expected, _MAXIMUM_IDENTIFIER)
        try:
            return value.decode("ascii")
        except UnicodeDecodeError as error:
            raise EnvelopeError("identifier is not ASCII") from error

    def _read_varint(self) -> int:
        start = self._offset
        value = 0
        for shift in range(0, 64, 7):
            if self._offset >= len(self._data):
                raise EnvelopeError("envelope is truncated")
            byte = self._data[self._offset]
            self._offset += 1
            if shift == 63 and byte > 1:
                raise EnvelopeError("varint overflows u64")
            value |= (byte & 0x7F) << shift
            if not byte & 0x80:
                canonical = bytearray()
                _varint(canonical, value)
                if bytes(canonical) != self._data[start:self._offset]:
                    raise EnvelopeError("varint is not minimal")
                return value
        raise EnvelopeError("varint is too long")
