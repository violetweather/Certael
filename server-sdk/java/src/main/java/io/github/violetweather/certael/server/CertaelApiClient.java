package io.github.violetweather.certael.server;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.databind.DeserializationFeature;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import java.io.IOException;
import java.io.InputStream;
import java.net.URI;
import java.net.URLEncoder;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.Objects;
import java.util.function.Supplier;
import javax.net.ssl.SSLContext;

/**
 * Certael control-plane client over mTLS. Pass an {@link SSLContext} initialized with the
 * workload client certificate. Redirects are refused and responses are capped at 1 MiB.
 * Byte fields are base64 strings, as the Core API expects.
 */
public final class CertaelApiClient {
    private static final int MAXIMUM_RESPONSE_BYTES = 1 << 20;
    private final URI baseUri;
    private final HttpClient http;
    private final Supplier<String> accessToken;
    private final ObjectMapper json = new ObjectMapper()
            .setSerializationInclusion(JsonInclude.Include.NON_NULL)
            .configure(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES, false);

    public CertaelApiClient(URI baseUri, SSLContext mutualTls, Supplier<String> accessToken) {
        boolean loopback = "localhost".equals(baseUri.getHost()) || "127.0.0.1".equals(baseUri.getHost());
        if (!("https".equals(baseUri.getScheme()) || ("http".equals(baseUri.getScheme()) && loopback))
                || baseUri.getUserInfo() != null || baseUri.getQuery() != null || baseUri.getFragment() != null)
            throw new IllegalArgumentException("Certael API base URL must be HTTPS or loopback HTTP without credentials.");
        this.baseUri = baseUri;
        this.accessToken = Objects.requireNonNull(accessToken);
        this.http = HttpClient.newBuilder().sslContext(mutualTls).followRedirects(HttpClient.Redirect.NEVER)
                .connectTimeout(Duration.ofSeconds(10)).build();
    }

    public record IssueTicketRequest(String tenantId, String gameId, String environmentId, String playerSubject,
            String matchId, String serverId, String buildId, String protectionProfile, String ephemeralPublicKey) { }

    public record SignedBootstrapTicket(String claims, String signature, String keyId) { }

    public record RedeemSessionRequest(SignedBootstrapTicket ticket, String ephemeralPublicKey, String challenge,
            String possessionSignature) { }

    public record ActiveSession(String sessionId, String gameId, String environmentId, String playerSubject,
            String matchId, String serverId, String buildId, String expiresAt, long initialSequence,
            String bindingDigest, int protocolMinimum, int protocolMaximum, String protectionProfileId) { }

    public record SessionOperation(String tenantId, String environmentId, String authoritativeServerId) { }

    public record SessionRevocation(String tenantId, String environmentId, String authoritativeServerId,
            String reason) { }

    public record RenewedSession(String sessionId, String expiresAt) { }

    public record PlayerReportRequest(String tenantId, String gameId, String environmentId, String reportedSubject,
            String reporterSubject, String matchId, String category, String description) { }

    public record PlayerReportReceipt(String reportId, boolean duplicate, boolean escalated, String caseId) { }

    public static final class ApiException extends IOException {
        private static final long serialVersionUID = 1L;
        private final int status;
        private final String reason;

        ApiException(int status, String reason) {
            super("Certael API returned " + status + (reason == null ? "" : " " + reason));
            this.status = status;
            this.reason = reason;
        }

        public int status() { return status; }
        public String reason() { return reason; }
    }

    public SignedBootstrapTicket issueTicket(IssueTicketRequest request) throws IOException, InterruptedException {
        return postJson("/v1/sessions/tickets", request, SignedBootstrapTicket.class);
    }

    public ActiveSession redeemSession(RedeemSessionRequest request) throws IOException, InterruptedException {
        return postJson("/v1/sessions/redeem", request, ActiveSession.class);
    }

    public RenewedSession renewSession(String sessionId, SessionOperation request)
            throws IOException, InterruptedException {
        return postJson("/v1/sessions/" + segment(sessionId) + "/renew", request, RenewedSession.class);
    }

    public void revokeSession(String sessionId, SessionRevocation request) throws IOException, InterruptedException {
        postJson("/v1/sessions/" + segment(sessionId) + "/revoke", request, Void.class);
    }

    public PlayerReportReceipt submitPlayerReport(PlayerReportRequest request)
            throws IOException, InterruptedException {
        return postJson("/v1/player-reports", request, PlayerReportReceipt.class);
    }

    public byte[] createAgentSession(byte[] body) throws IOException, InterruptedException {
        return postProtobuf("/v1/agent/sessions", body);
    }

    public byte[] exchangeAgentChallenge(String agentSessionId, byte[] body) throws IOException, InterruptedException {
        return postProtobuf("/v1/agent/sessions/" + segment(agentSessionId) + "/challenge", body);
    }

    public void submitAgentReport(String agentSessionId, byte[] body) throws IOException, InterruptedException {
        postProtobuf("/v1/agent/sessions/" + segment(agentSessionId) + "/reports", body);
    }

    public byte[] agentHealth(String agentSessionId, byte[] body) throws IOException, InterruptedException {
        return postProtobuf("/v1/agent/sessions/" + segment(agentSessionId) + "/health", body);
    }

    public byte[] revokeAgentSession(String agentSessionId, byte[] body) throws IOException, InterruptedException {
        return postProtobuf("/v1/agent/sessions/" + segment(agentSessionId) + "/revoke", body);
    }

    private <T> T postJson(String path, Object body, Class<T> type) throws IOException, InterruptedException {
        byte[] response = send(path, "application/json", json.writeValueAsBytes(body));
        if (type == Void.class || response.length == 0) return null;
        return json.readValue(response, type);
    }

    private byte[] postProtobuf(String path, byte[] body) throws IOException, InterruptedException {
        if (body == null || body.length == 0 || body.length > 64 * 1024)
            throw new IllegalArgumentException("Certael binary request size is invalid.");
        return send(path, "application/x-protobuf", body);
    }

    private byte[] send(String path, String contentType, byte[] body) throws IOException, InterruptedException {
        if (!path.startsWith("/") || path.startsWith("//"))
            throw new IllegalArgumentException("Certael API path must be root-relative.");
        URI target = baseUri.resolve(path);
        if (!Objects.equals(target.getAuthority(), baseUri.getAuthority()))
            throw new IllegalArgumentException("Certael API path changed origin.");
        HttpRequest request = HttpRequest.newBuilder(target).timeout(Duration.ofSeconds(30))
                .header("Content-Type", contentType).header("Accept", contentType)
                .header("Authorization", "Bearer " + accessToken.get())
                .POST(HttpRequest.BodyPublishers.ofByteArray(body)).build();
        HttpResponse<InputStream> response = http.send(request, HttpResponse.BodyHandlers.ofInputStream());
        byte[] payload;
        try (InputStream stream = response.body()) {
            payload = stream.readNBytes(MAXIMUM_RESPONSE_BYTES + 1);
        }
        if (payload.length > MAXIMUM_RESPONSE_BYTES) throw new ApiException(response.statusCode(), "RESPONSE_TOO_LARGE");
        if (response.statusCode() < 200 || response.statusCode() > 299) {
            String reason = null;
            try {
                JsonNode problem = json.readTree(payload);
                if (problem != null && problem.hasNonNull("error")) reason = problem.get("error").asText();
                else if (problem != null && problem.hasNonNull("title")) reason = problem.get("title").asText();
            } catch (IOException ignored) {
                reason = null;
            }
            throw new ApiException(response.statusCode(), reason);
        }
        return payload;
    }

    private static String segment(String value) {
        if (value == null || value.isEmpty() || value.length() > 256 || value.contains("/") || value.contains("\\"))
            throw new IllegalArgumentException("Certael API identifier is invalid.");
        return URLEncoder.encode(value, StandardCharsets.UTF_8).replace("+", "%20");
    }
}
