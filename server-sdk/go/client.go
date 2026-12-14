package certael

import (
	"bytes"
	"context"
	"crypto/tls"
	"crypto/x509"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strings"
	"time"
)

const maximumResponseBytes = 1 << 20

// TokenSource returns a certificate-bound access token for each request.
type TokenSource func(ctx context.Context) (string, error)

// APIClient calls the Certael control plane over mTLS. Redirects are refused and
// responses are capped at 1 MiB.
type APIClient struct {
	baseURL *url.URL
	http    *http.Client
	token   TokenSource
}

// APIError carries the HTTP status and the API's public error code, if any.
type APIError struct {
	Status int
	Reason string
}

func (e *APIError) Error() string {
	return fmt.Sprintf("certael: API returned %d %s", e.Status, e.Reason)
}

// NewAPIClient builds a client. baseURL must be HTTPS (loopback HTTP is allowed for
// development). certificate is the workload client certificate presented for mTLS.
// rootCAs may be nil to use the system roots.
func NewAPIClient(baseURL string, certificate tls.Certificate, token TokenSource, rootCAs *x509.CertPool) (*APIClient, error) {
	parsed, err := url.Parse(baseURL)
	if err != nil {
		return nil, err
	}
	loopback := parsed.Hostname() == "localhost" || parsed.Hostname() == "127.0.0.1" || parsed.Hostname() == "::1"
	if (parsed.Scheme != "https" && !(parsed.Scheme == "http" && loopback)) || parsed.User != nil ||
		parsed.RawQuery != "" || parsed.Fragment != "" {
		return nil, errors.New("certael: base URL must be HTTPS or loopback HTTP without credentials")
	}
	// TLS 1.3 is required: Go 1.24+ then negotiates the hybrid post-quantum
	// X25519MLKEM768 key exchange by default when the server supports it.
	tlsConfig := &tls.Config{MinVersion: tls.VersionTLS13, Certificates: []tls.Certificate{certificate}}
	if rootCAs != nil {
		tlsConfig.RootCAs = rootCAs
	}
	return &APIClient{
		baseURL: parsed,
		token:   token,
		http: &http.Client{
			Timeout:       30 * time.Second,
			Transport:     &http.Transport{TLSClientConfig: tlsConfig, ForceAttemptHTTP2: true, MaxIdleConnsPerHost: 64},
			CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse },
		},
	}, nil
}

// IssueTicketRequest asks Core for a 60-second single-use bootstrap ticket.
type IssueTicketRequest struct {
	TenantID           string `json:"tenantId"`
	GameID             string `json:"gameId"`
	EnvironmentID      string `json:"environmentId"`
	PlayerSubject      string `json:"playerSubject"`
	MatchID            string `json:"matchId"`
	ServerID           string `json:"serverId"`
	BuildID            string `json:"buildId"`
	ProtectionProfile  string `json:"protectionProfile"`
	EphemeralPublicKey []byte `json:"ephemeralPublicKey"`
}

// SignedBootstrapTicket is opaque to the game server; forward it to redemption.
type SignedBootstrapTicket struct {
	Claims    []byte `json:"claims"`
	Signature []byte `json:"signature"`
	KeyID     string `json:"keyId"`
}

type RedeemSessionRequest struct {
	Ticket              SignedBootstrapTicket `json:"ticket"`
	EphemeralPublicKey  []byte                `json:"ephemeralPublicKey"`
	Challenge           []byte                `json:"challenge"`
	PossessionSignature []byte                `json:"possessionSignature"`
}

type ActiveSession struct {
	SessionID           string    `json:"sessionId"`
	GameID              string    `json:"gameId"`
	EnvironmentID       string    `json:"environmentId"`
	PlayerSubject       string    `json:"playerSubject"`
	MatchID             string    `json:"matchId"`
	ServerID            string    `json:"serverId"`
	BuildID             string    `json:"buildId"`
	ExpiresAt           time.Time `json:"expiresAt"`
	InitialSequence     uint64    `json:"initialSequence"`
	BindingDigest       []byte    `json:"bindingDigest"`
	ProtocolMinimum     uint32    `json:"protocolMinimum"`
	ProtocolMaximum     uint32    `json:"protocolMaximum"`
	ProtectionProfileID string    `json:"protectionProfileId"`
}

type SessionOperation struct {
	TenantID              string `json:"tenantId"`
	EnvironmentID         string `json:"environmentId"`
	AuthoritativeServerID string `json:"authoritativeServerId"`
}

type SessionRevocation struct {
	SessionOperation
	Reason string `json:"reason"`
}

type PlayerReportRequest struct {
	TenantID        string `json:"tenantId"`
	GameID          string `json:"gameId"`
	EnvironmentID   string `json:"environmentId"`
	ReportedSubject string `json:"reportedSubject"`
	ReporterSubject string `json:"reporterSubject"`
	MatchID         string `json:"matchId,omitempty"`
	Category        string `json:"category"`
	Description     string `json:"description,omitempty"`
}

type PlayerReportReceipt struct {
	ReportID  string  `json:"reportId"`
	Duplicate bool    `json:"duplicate"`
	Escalated bool    `json:"escalated"`
	CaseID    *string `json:"caseId"`
}

func (c *APIClient) IssueTicket(ctx context.Context, request IssueTicketRequest) (*SignedBootstrapTicket, error) {
	var ticket SignedBootstrapTicket
	return &ticket, c.postJSON(ctx, "/v1/sessions/tickets", request, &ticket)
}

func (c *APIClient) RedeemSession(ctx context.Context, request RedeemSessionRequest) (*ActiveSession, error) {
	var session ActiveSession
	return &session, c.postJSON(ctx, "/v1/sessions/redeem", request, &session)
}

func (c *APIClient) RenewSession(ctx context.Context, sessionID string, request SessionOperation) (time.Time, error) {
	var renewed struct {
		ExpiresAt time.Time `json:"expiresAt"`
	}
	err := c.postJSON(ctx, "/v1/sessions/"+segment(sessionID)+"/renew", request, &renewed)
	return renewed.ExpiresAt, err
}

func (c *APIClient) RevokeSession(ctx context.Context, sessionID string, request SessionRevocation) error {
	return c.postJSON(ctx, "/v1/sessions/"+segment(sessionID)+"/revoke", request, nil)
}

func (c *APIClient) SubmitPlayerReport(ctx context.Context, request PlayerReportRequest) (*PlayerReportReceipt, error) {
	var receipt PlayerReportReceipt
	return &receipt, c.postJSON(ctx, "/v1/player-reports", request, &receipt)
}

// CreateAgentSession posts a canonical Agent launch request (protobuf, max 64 KiB).
func (c *APIClient) CreateAgentSession(ctx context.Context, body []byte) ([]byte, error) {
	return c.postProtobuf(ctx, "/v1/agent/sessions", body)
}

func (c *APIClient) ExchangeAgentChallenge(ctx context.Context, agentSessionID string, body []byte) ([]byte, error) {
	return c.postProtobuf(ctx, "/v1/agent/sessions/"+segment(agentSessionID)+"/challenge", body)
}

func (c *APIClient) SubmitAgentReport(ctx context.Context, agentSessionID string, body []byte) error {
	_, err := c.postProtobuf(ctx, "/v1/agent/sessions/"+segment(agentSessionID)+"/reports", body)
	return err
}

func (c *APIClient) AgentHealth(ctx context.Context, agentSessionID string, body []byte) ([]byte, error) {
	return c.postProtobuf(ctx, "/v1/agent/sessions/"+segment(agentSessionID)+"/health", body)
}

func (c *APIClient) RevokeAgentSession(ctx context.Context, agentSessionID string, body []byte) ([]byte, error) {
	return c.postProtobuf(ctx, "/v1/agent/sessions/"+segment(agentSessionID)+"/revoke", body)
}

func (c *APIClient) postJSON(ctx context.Context, path string, body any, output any) error {
	encoded, err := json.Marshal(body)
	if err != nil {
		return err
	}
	response, err := c.send(ctx, path, "application/json", encoded)
	if err != nil {
		return err
	}
	if output == nil || len(response) == 0 {
		return nil
	}
	return json.Unmarshal(response, output)
}

func (c *APIClient) postProtobuf(ctx context.Context, path string, body []byte) ([]byte, error) {
	if len(body) == 0 || len(body) > 64*1024 {
		return nil, errors.New("certael: binary request size is invalid")
	}
	return c.send(ctx, path, "application/x-protobuf", body)
}

func (c *APIClient) send(ctx context.Context, path, contentType string, body []byte) ([]byte, error) {
	if !strings.HasPrefix(path, "/") || strings.HasPrefix(path, "//") {
		return nil, errors.New("certael: path must be root-relative")
	}
	target := c.baseURL.ResolveReference(&url.URL{Path: path})
	request, err := http.NewRequestWithContext(ctx, http.MethodPost, target.String(), bytes.NewReader(body))
	if err != nil {
		return nil, err
	}
	request.Header.Set("Content-Type", contentType)
	request.Header.Set("Accept", contentType)
	if c.token != nil {
		token, err := c.token(ctx)
		if err != nil {
			return nil, err
		}
		request.Header.Set("Authorization", "Bearer "+token)
	}
	response, err := c.http.Do(request)
	if err != nil {
		return nil, err
	}
	defer response.Body.Close()
	payload, err := io.ReadAll(io.LimitReader(response.Body, maximumResponseBytes+1))
	if err != nil {
		return nil, err
	}
	if len(payload) > maximumResponseBytes {
		return nil, &APIError{Status: response.StatusCode, Reason: "RESPONSE_TOO_LARGE"}
	}
	if response.StatusCode < 200 || response.StatusCode > 299 {
		var problem struct {
			Error string `json:"error"`
			Title string `json:"title"`
		}
		_ = json.Unmarshal(payload, &problem)
		reason := problem.Error
		if reason == "" {
			reason = problem.Title
		}
		return nil, &APIError{Status: response.StatusCode, Reason: reason}
	}
	return payload, nil
}

func segment(value string) string {
	if value == "" || len(value) > 256 || strings.ContainsAny(value, "/\\") {
		panic("certael: API identifier is invalid")
	}
	return url.PathEscape(value)
}
