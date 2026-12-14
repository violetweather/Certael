package certael

import (
	"crypto/sha256"
	"encoding/binary"
	"time"
)

// SessionBinding is the server-owned session binding loaded from your session
// store. Never accept any of these fields from a client.
type SessionBinding struct {
	TenantID            string
	GameID              string
	EnvironmentID       string
	SessionID           string
	PlayerSubject       string
	ServerID            string
	MatchID             string
	BuildID             string
	ProtectionProfileID string
	SigningKeyID        string
	BindingDigest       [32]byte
	EphemeralPublicKey  [32]byte
	ProtocolMinimum     uint32
	ProtocolMaximum     uint32
	MinimumSequence     uint64
	MaximumSequence     uint64
	ExpiresAt           time.Time
}

// SessionBindingDigest recomputes the canonical binding digest: SHA-256 over each
// identity field as a big-endian uint64 length plus UTF-8 bytes, then the protocol
// range as two big-endian uint32 values. Matches the .NET, TypeScript, Rust, Java,
// and Python SDKs byte for byte.
func SessionBindingDigest(b *SessionBinding) [32]byte {
	hash := sha256.New()
	var length [8]byte
	for _, value := range []string{b.SessionID, b.TenantID, b.GameID, b.EnvironmentID, b.PlayerSubject,
		b.MatchID, b.ServerID, b.BuildID, b.ProtectionProfileID, b.SigningKeyID} {
		binary.BigEndian.PutUint64(length[:], uint64(len(value)))
		hash.Write(length[:])
		hash.Write([]byte(value))
	}
	var protocols [8]byte
	binary.BigEndian.PutUint32(protocols[0:4], b.ProtocolMinimum)
	binary.BigEndian.PutUint32(protocols[4:8], b.ProtocolMaximum)
	hash.Write(protocols[:])
	var digest [32]byte
	copy(digest[:], hash.Sum(nil))
	return digest
}

// ReplayDigest is SHA-256 over each part as a big-endian uint32 length plus bytes.
func ReplayDigest(parts ...[]byte) [32]byte {
	hash := sha256.New()
	var length [4]byte
	for _, part := range parts {
		binary.BigEndian.PutUint32(length[:], uint32(len(part)))
		hash.Write(length[:])
		hash.Write(part)
	}
	var digest [32]byte
	copy(digest[:], hash.Sum(nil))
	return digest
}
