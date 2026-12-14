package certael

import (
	"bytes"
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"encoding/hex"
	"errors"
	"os"
	"strings"
	"testing"
	"time"
)

func vectorEnvelope() ActionEnvelope {
	var digest [32]byte
	for i := range digest {
		digest[i] = 7
	}
	id, _ := hex.DecodeString("00112233445566778899aabbccddeeff")
	var actionID [16]byte
	copy(actionID[:], id)
	return ActionEnvelope{
		ProtocolMajor: 1, SessionID: "session", Sequence: 9, ActionID: actionID,
		ActionType: "inventory.craft", RequestSchema: "example.Craft.v1", SchemaVersion: 1,
		SessionBindingDigest: digest, ClientMonotonicMicros: 123456, Payload: []byte{1, 2, 3},
		PossessionProof: make([]byte, 64),
	}
}

func TestGoldenVector(t *testing.T) {
	raw, err := os.ReadFile("../../protocol/vectors/action-envelope-v1.txt")
	if err != nil {
		t.Fatal(err)
	}
	expected := map[string]string{}
	for _, line := range strings.Split(strings.TrimSpace(string(raw)), "\n") {
		name, value, _ := strings.Cut(strings.TrimSpace(line), "=")
		expected[name] = value
	}
	envelope := vectorEnvelope()
	signed, err := envelope.SignedBytes()
	if err != nil || hex.EncodeToString(signed) != expected["signed"] {
		t.Fatalf("signed bytes differ from the Rust golden vector: %v", err)
	}
	encoded, err := envelope.Encode()
	if err != nil || hex.EncodeToString(encoded) != expected["envelope"] {
		t.Fatalf("envelope differs from the Rust golden vector: %v", err)
	}
	decoded, err := DecodeEnvelope(encoded)
	if err != nil || decoded.Sequence != 9 || !bytes.Equal(decoded.Payload, []byte{1, 2, 3}) {
		t.Fatalf("round trip failed: %v", err)
	}
}

func TestRejectsNonCanonicalInput(t *testing.T) {
	envelope := vectorEnvelope()
	encoded, _ := envelope.Encode()
	if _, err := DecodeEnvelope(append(append([]byte{}, encoded...), 0x70, 0x01)); err == nil {
		t.Fatal("trailing field accepted")
	}
	// Over-long varint for protocol_major (0x81 0x00 instead of 0x01).
	padded := append([]byte{0x08, 0x81, 0x00}, encoded[2:]...)
	if _, err := DecodeEnvelope(padded); err == nil {
		t.Fatal("non-minimal varint accepted")
	}
}

func signedFixture(t *testing.T) (*SessionBinding, []byte, ed25519.PrivateKey) {
	t.Helper()
	public, private, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	binding := &SessionBinding{
		TenantID: "studio", GameID: "arena", EnvironmentID: "production", SessionID: "session",
		PlayerSubject: "player-1", ServerID: "server-1", MatchID: "match-1", BuildID: "build-1",
		ProtectionProfileID: "competitive", SigningKeyID: "ticket-1", ProtocolMinimum: 1,
		ProtocolMaximum: 1, MinimumSequence: 9, MaximumSequence: 1000, ExpiresAt: time.Now().Add(time.Hour),
	}
	copy(binding.EphemeralPublicKey[:], public)
	binding.BindingDigest = SessionBindingDigest(binding)
	envelope := vectorEnvelope()
	envelope.SessionBindingDigest = binding.BindingDigest
	signed, _ := envelope.SignedBytes()
	envelope.PossessionProof = ed25519.Sign(private, append([]byte("certael.action.v1\x00"), signed...))
	encoded, err := envelope.Encode()
	if err != nil {
		t.Fatal(err)
	}
	return binding, encoded, private
}

func TestVerifyEnvelope(t *testing.T) {
	binding, encoded, _ := signedFixture(t)
	action, err := VerifyEnvelope(encoded, binding, MaximumPayloadBytes)
	if err != nil {
		t.Fatal(err)
	}
	if action.ActionID != "00112233-4455-6677-8899-aabbccddeeff" || action.Sequence != 9 {
		t.Fatalf("unexpected action %+v", action)
	}
	tampered := append([]byte{}, encoded...)
	tampered[len(tampered)-1] ^= 1
	if _, err := VerifyEnvelope(tampered, binding, MaximumPayloadBytes); !errors.Is(err, ErrInvalidProof) {
		t.Fatalf("tampered proof: %v", err)
	}
	other := *binding
	other.SessionID = "other"
	if _, err := VerifyEnvelope(encoded, &other, MaximumPayloadBytes); !errors.Is(err, ErrInvalidEnvelope) {
		t.Fatalf("cross-session envelope: %v", err)
	}
}

type memorySessions struct{ binding *SessionBinding }

func (m memorySessions) Find(context.Context, string) (*SessionBinding, error) { return m.binding, nil }

type memoryAdmission struct {
	seen map[string]bool
	head *ChainHead
}

func (m *memoryAdmission) Reserve(_ context.Context, sessionID, actionID string, expected *ChainHead, next ChainHead) (Admission, error) {
	key := sessionID + "/" + actionID
	if m.seen[key] {
		return Duplicate, nil
	}
	if (m.head == nil) != (expected == nil) || (expected != nil && *expected != *m.head) {
		return Replay, nil
	}
	m.head = &next
	m.seen[key] = true
	return Reserved, nil
}

type memoryTransaction struct {
	revision  uint64
	events    int
	committed bool
}

func (m *memoryTransaction) State() int               { return 41 }
func (m *memoryTransaction) Revision() uint64         { return m.revision }
func (m *memoryTransaction) Rollback(context.Context) {}
func (m *memoryTransaction) StageEvent(context.Context, AuthoritativeEvent) error {
	m.events++
	return nil
}
func (m *memoryTransaction) StageResult(context.Context, string, ActionResult[int]) error { return nil }
func (m *memoryTransaction) Commit(context.Context) (uint64, error) {
	m.committed = true
	return m.revision + 1, nil
}

type memoryFactory struct{ transaction *memoryTransaction }

func (m memoryFactory) Begin(context.Context, *SessionBinding) (Transaction[int, int], error) {
	return m.transaction, nil
}

func TestHandleActionAcceptsOnceThenRejectsDuplicate(t *testing.T) {
	binding, encoded, _ := signedFixture(t)
	admission := &memoryAdmission{seen: map[string]bool{}}
	transaction := &memoryTransaction{revision: 4}
	execute := func(_ context.Context, action *VerifiedAction, state int) (Executed[int], error) {
		return Executed[int]{Response: state + 1, Event: AuthoritativeEvent{EventID: "event-1",
			EventType: "inventory.crafted", SchemaVersion: 1, Payload: action.Payload}}, nil
	}
	first := HandleAction[int, int](context.Background(), encoded, "session", memorySessions{binding}, admission,
		memoryFactory{transaction}, HandleOptions{}, execute)
	if first.Outcome != Accepted || first.Response != 42 || first.Revision != 5 || !transaction.committed {
		t.Fatalf("unexpected first result %+v", first)
	}
	second := HandleAction[int, int](context.Background(), encoded, "session", memorySessions{binding}, admission,
		memoryFactory{&memoryTransaction{}}, HandleOptions{}, execute)
	if second.Outcome != Rejected || second.PublicReason != "DUPLICATE_ACTION" {
		t.Fatalf("duplicate not rejected: %+v", second)
	}
}

func TestHandleActionRejectsExpiredSession(t *testing.T) {
	binding, encoded, _ := signedFixture(t)
	binding.ExpiresAt = time.Now().Add(-time.Second)
	result := HandleAction[int, int](context.Background(), encoded, "session", memorySessions{binding},
		&memoryAdmission{seen: map[string]bool{}}, memoryFactory{&memoryTransaction{}}, HandleOptions{},
		func(context.Context, *VerifiedAction, int) (Executed[int], error) { return Executed[int]{}, nil })
	if result.PublicReason != "SESSION_EXPIRED" {
		t.Fatalf("expired session accepted: %+v", result)
	}
}

func TestAdmissionRequiresExactPredecessor(t *testing.T) {
	binding, encoded, _ := signedFixture(t)
	binding.MinimumSequence = 1
	for _, head := range []*ChainHead{nil, {Sequence: 7}, {Sequence: 8, Digest: [32]byte{1}}} {
		store := &memoryAdmission{seen: map[string]bool{}, head: head}
		result := HandleAction[int, int](context.Background(), encoded, "session", memorySessions{binding},
			store, memoryFactory{&memoryTransaction{}}, HandleOptions{},
			func(context.Context, *VerifiedAction, int) (Executed[int], error) {
				t.Fatal("A missing or mismatched predecessor must not execute")
				return Executed[int]{}, nil
			})
		if result.PublicReason != "REPLAY" || len(store.seen) != 0 || store.head != head {
			t.Fatalf("unexpected admission: %+v", result)
		}
	}
}
