// Package certael is the authoritative game-server SDK for Certael.
//
// The client requests; the authoritative server decides and commits. This package
// verifies a client's canonical action envelope against the server-owned session
// binding, enforces sequence and admission rules, and runs your trusted mutation
// inside your transaction so the result and its events commit together.
package certael

import (
	"bytes"
	"crypto/ed25519"
	"crypto/sha256"
	"errors"
	"fmt"
)

const (
	protocolMajor        = 1
	protocolMinor        = 0
	maxIdentifier        = 128
	MaximumPayloadBytes  = 64 * 1024
	maximumEnvelopeBytes = MaximumPayloadBytes + 2048
)

var (
	ErrInvalidBinding  = errors.New("certael: trusted session binding is invalid")
	ErrInvalidSize     = errors.New("certael: envelope size is invalid")
	ErrInvalidEnvelope = errors.New("certael: envelope is malformed, non-canonical, or bound to another session")
	ErrInvalidProof    = errors.New("certael: possession proof is invalid")
)

var actionDomain = []byte("certael.action.v1\x00")

// ActionEnvelope is the canonical action envelope, protocol 1.
type ActionEnvelope struct {
	ProtocolMajor         uint32
	ProtocolMinor         uint32
	SessionID             string
	Sequence              uint64
	ActionID              [16]byte
	ActionType            string
	RequestSchema         string
	SchemaVersion         uint32
	SessionBindingDigest  [32]byte
	ClientMonotonicMicros int64
	Payload               []byte
	PreviousActionDigest  [32]byte
	PossessionProof       []byte
}

// VerifiedAction is a verified, still untrusted request. The signature proves
// possession of the session key, not that the request is fair. Validate Payload
// against server-owned state before mutating anything.
type VerifiedAction struct {
	ActionID              string
	Sequence              uint64
	ActionType            string
	RequestSchema         string
	SchemaVersion         uint32
	ProtocolMajor         uint32
	ClientMonotonicMicros int64
	Payload               []byte
	PreviousActionDigest  [32]byte
	SignedDigest          [32]byte
	CanonicalEnvelope     []byte
}

// VerifyEnvelope strictly decodes and verifies one canonical action envelope.
func VerifyEnvelope(envelope []byte, binding *SessionBinding, maximumPayload int) (*VerifiedAction, error) {
	if binding == nil || binding.ProtocolMinimum == 0 || binding.ProtocolMaximum < binding.ProtocolMinimum ||
		binding.MaximumSequence < binding.MinimumSequence || maximumPayload <= 0 || maximumPayload > MaximumPayloadBytes {
		return nil, ErrInvalidBinding
	}
	if len(envelope) == 0 || len(envelope) > maximumPayload+2048 {
		return nil, ErrInvalidSize
	}
	decoded, err := DecodeEnvelope(envelope)
	if err != nil {
		return nil, ErrInvalidEnvelope
	}
	if decoded.SessionID != binding.SessionID || decoded.SessionBindingDigest != binding.BindingDigest ||
		decoded.ProtocolMajor < binding.ProtocolMinimum || decoded.ProtocolMajor > binding.ProtocolMaximum ||
		len(decoded.Payload) > maximumPayload {
		return nil, ErrInvalidEnvelope
	}
	signed, err := decoded.SignedBytes()
	if err != nil {
		return nil, ErrInvalidEnvelope
	}
	message := append(append([]byte{}, actionDomain...), signed...)
	if !ed25519.Verify(ed25519.PublicKey(binding.EphemeralPublicKey[:]), message, decoded.PossessionProof) {
		return nil, ErrInvalidProof
	}
	return &VerifiedAction{
		ActionID:              formatUUID(decoded.ActionID),
		Sequence:              decoded.Sequence,
		ActionType:            decoded.ActionType,
		RequestSchema:         decoded.RequestSchema,
		SchemaVersion:         decoded.SchemaVersion,
		ProtocolMajor:         decoded.ProtocolMajor,
		ClientMonotonicMicros: decoded.ClientMonotonicMicros,
		Payload:               decoded.Payload,
		PreviousActionDigest:  decoded.PreviousActionDigest,
		SignedDigest:          sha256.Sum256(signed),
		CanonicalEnvelope:     append([]byte{}, envelope...),
	}, nil
}

// SignedBytes returns fields 1-12, the bytes covered by the possession proof.
func (e *ActionEnvelope) SignedBytes() ([]byte, error) {
	if err := e.validate(false); err != nil {
		return nil, err
	}
	out := make([]byte, 0, 192+len(e.Payload))
	out = fieldVarint(out, 1, uint64(e.ProtocolMajor))
	out = fieldVarint(out, 2, uint64(e.ProtocolMinor))
	out = fieldBytes(out, 3, []byte(e.SessionID))
	out = fieldVarint(out, 4, e.Sequence)
	out = fieldBytes(out, 5, e.ActionID[:])
	out = fieldBytes(out, 6, []byte(e.ActionType))
	out = fieldBytes(out, 7, []byte(e.RequestSchema))
	out = fieldVarint(out, 8, uint64(e.SchemaVersion))
	out = fieldBytes(out, 9, e.SessionBindingDigest[:])
	out = fieldVarint(out, 10, uint64(e.ClientMonotonicMicros))
	out = fieldBytes(out, 11, e.Payload)
	out = fieldBytes(out, 12, e.PreviousActionDigest[:])
	return out, nil
}

// Encode returns the full canonical envelope including the possession proof.
func (e *ActionEnvelope) Encode() ([]byte, error) {
	if err := e.validate(true); err != nil {
		return nil, err
	}
	out, err := e.SignedBytes()
	if err != nil {
		return nil, err
	}
	return fieldBytes(out, 13, e.PossessionProof), nil
}

// DecodeEnvelope strictly decodes a canonical envelope. Any field order, varint,
// or length that the canonical encoder would not produce is rejected.
func DecodeEnvelope(input []byte) (*ActionEnvelope, error) {
	if len(input) == 0 || len(input) > maximumEnvelopeBytes {
		return nil, ErrInvalidEnvelope
	}
	d := decoder{input: input}
	var e ActionEnvelope
	var err error
	var value uint64
	if value, err = d.varintField(1); err != nil || value > 0xffffffff {
		return nil, ErrInvalidEnvelope
	}
	e.ProtocolMajor = uint32(value)
	if value, err = d.varintField(2); err != nil || value > 0xffffffff {
		return nil, ErrInvalidEnvelope
	}
	e.ProtocolMinor = uint32(value)
	if e.SessionID, err = d.stringField(3, maxIdentifier); err != nil {
		return nil, err
	}
	if e.Sequence, err = d.varintField(4); err != nil {
		return nil, err
	}
	actionID, err := d.bytesField(5, 16)
	if err != nil || len(actionID) != 16 {
		return nil, ErrInvalidEnvelope
	}
	copy(e.ActionID[:], actionID)
	if e.ActionType, err = d.stringField(6, maxIdentifier); err != nil {
		return nil, err
	}
	if e.RequestSchema, err = d.stringField(7, maxIdentifier); err != nil {
		return nil, err
	}
	if value, err = d.varintField(8); err != nil || value > 0xffffffff {
		return nil, ErrInvalidEnvelope
	}
	e.SchemaVersion = uint32(value)
	digest, err := d.bytesField(9, 32)
	if err != nil || len(digest) != 32 {
		return nil, ErrInvalidEnvelope
	}
	copy(e.SessionBindingDigest[:], digest)
	if value, err = d.varintField(10); err != nil || value > 1<<63-1 {
		return nil, ErrInvalidEnvelope
	}
	e.ClientMonotonicMicros = int64(value)
	payload, err := d.bytesField(11, MaximumPayloadBytes)
	if err != nil {
		return nil, err
	}
	e.Payload = append([]byte{}, payload...)
	previous, err := d.bytesField(12, 32)
	if err != nil || len(previous) != 32 {
		return nil, ErrInvalidEnvelope
	}
	copy(e.PreviousActionDigest[:], previous)
	proof, err := d.bytesField(13, 64)
	if err != nil {
		return nil, err
	}
	e.PossessionProof = append([]byte{}, proof...)
	if d.offset != len(input) {
		return nil, ErrInvalidEnvelope
	}
	if err := e.validate(true); err != nil {
		return nil, err
	}
	canonical, err := e.Encode()
	if err != nil || !bytes.Equal(canonical, input) {
		return nil, ErrInvalidEnvelope
	}
	return &e, nil
}

func (e *ActionEnvelope) validate(requireProof bool) error {
	if e.ProtocolMajor != protocolMajor || e.ProtocolMinor > protocolMinor || !validIdentifier(e.SessionID) ||
		!validIdentifier(e.ActionType) || !validIdentifier(e.RequestSchema) || e.SchemaVersion == 0 ||
		e.ClientMonotonicMicros < 0 || len(e.Payload) > MaximumPayloadBytes ||
		(requireProof && len(e.PossessionProof) != ed25519.SignatureSize) {
		return ErrInvalidEnvelope
	}
	return nil
}

func validIdentifier(value string) bool {
	if len(value) == 0 || len(value) > maxIdentifier {
		return false
	}
	for i := 0; i < len(value); i++ {
		c := value[i]
		if !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '_' || c == '-') {
			return false
		}
	}
	return true
}

func fieldVarint(out []byte, field uint32, value uint64) []byte {
	return appendVarint(appendVarint(out, uint64(field)<<3), value)
}

func fieldBytes(out []byte, field uint32, value []byte) []byte {
	out = appendVarint(out, uint64(field)<<3|2)
	out = appendVarint(out, uint64(len(value)))
	return append(out, value...)
}

func appendVarint(out []byte, value uint64) []byte {
	for value >= 0x80 {
		out = append(out, byte(value)|0x80)
		value >>= 7
	}
	return append(out, byte(value))
}

type decoder struct {
	input     []byte
	offset    int
	lastField uint32
}

func (d *decoder) key(expected uint32, wire uint64) error {
	key, err := d.readVarint()
	if err != nil {
		return err
	}
	field := uint32(key >> 3)
	if field != expected || field <= d.lastField || key&7 != wire {
		return ErrInvalidEnvelope
	}
	d.lastField = field
	return nil
}

func (d *decoder) varintField(expected uint32) (uint64, error) {
	if err := d.key(expected, 0); err != nil {
		return 0, err
	}
	return d.readVarint()
}

func (d *decoder) bytesField(expected uint32, maximum int) ([]byte, error) {
	if err := d.key(expected, 2); err != nil {
		return nil, err
	}
	length, err := d.readVarint()
	if err != nil {
		return nil, err
	}
	if length > uint64(maximum) || uint64(d.offset)+length > uint64(len(d.input)) {
		return nil, ErrInvalidEnvelope
	}
	start := d.offset
	d.offset += int(length)
	return d.input[start:d.offset], nil
}

func (d *decoder) stringField(expected uint32, maximum int) (string, error) {
	value, err := d.bytesField(expected, maximum)
	if err != nil {
		return "", err
	}
	// Identifiers are ASCII; validate() rejects anything else.
	return string(value), nil
}

func (d *decoder) readVarint() (uint64, error) {
	start := d.offset
	var value uint64
	for shift := uint(0); shift <= 63; shift += 7 {
		if d.offset >= len(d.input) {
			return 0, ErrInvalidEnvelope
		}
		b := d.input[d.offset]
		d.offset++
		if shift == 63 && b > 1 {
			return 0, ErrInvalidEnvelope
		}
		value |= uint64(b&0x7f) << shift
		if b&0x80 == 0 {
			if !bytes.Equal(appendVarint(nil, value), d.input[start:d.offset]) {
				return 0, ErrInvalidEnvelope
			}
			return value, nil
		}
	}
	return 0, ErrInvalidEnvelope
}

func formatUUID(id [16]byte) string {
	return fmt.Sprintf("%x-%x-%x-%x-%x", id[0:4], id[4:6], id[6:8], id[8:10], id[10:16])
}
