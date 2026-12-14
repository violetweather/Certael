from __future__ import annotations

import base64
import json
import ssl
import urllib.error
import urllib.parse
import urllib.request
from collections.abc import Callable
from typing import Any

_MAXIMUM_RESPONSE = 1 << 20


class ApiError(Exception):
    def __init__(self, status: int, reason: str | None) -> None:
        super().__init__(f"Certael API returned {status}{'' if reason is None else ' ' + reason}")
        self.status = status
        self.reason = reason


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):  # type: ignore[no-untyped-def]
        return None


class CertaelApiClient:
    """Certael control-plane client over mTLS, using only the standard library.

    ``ssl_context`` must load the workload client certificate
    (``context.load_cert_chain(cert, key)``). Redirects are refused and responses
    are capped at 1 MiB. This client blocks; call it from a thread pool (for
    example ``asyncio.to_thread``) inside async servers.
    """

    def __init__(self, base_url: str, ssl_context: ssl.SSLContext, access_token: Callable[[], str]) -> None:
        parsed = urllib.parse.urlsplit(base_url)
        loopback = parsed.hostname in ("localhost", "127.0.0.1", "::1")
        if (
            not (parsed.scheme == "https" or (parsed.scheme == "http" and loopback))
            or parsed.username
            or parsed.password
            or parsed.query
            or parsed.fragment
        ):
            raise ValueError("Certael API base URL must be HTTPS or loopback HTTP without credentials")
        self._base = base_url.rstrip("/")
        self._token = access_token
        self._opener = urllib.request.build_opener(
            urllib.request.HTTPSHandler(context=ssl_context), _NoRedirect()
        )

    # ---- sessions ---------------------------------------------------------

    def issue_ticket(
        self,
        *,
        tenant_id: str,
        game_id: str,
        environment_id: str,
        player_subject: str,
        match_id: str,
        server_id: str,
        build_id: str,
        protection_profile: str,
        ephemeral_public_key: bytes,
    ) -> dict[str, Any]:
        return self._json(
            "/v1/sessions/tickets",
            {
                "tenantId": tenant_id,
                "gameId": game_id,
                "environmentId": environment_id,
                "playerSubject": player_subject,
                "matchId": match_id,
                "serverId": server_id,
                "buildId": build_id,
                "protectionProfile": protection_profile,
                "ephemeralPublicKey": _b64(ephemeral_public_key),
            },
        )

    def redeem_session(
        self, *, ticket: dict[str, Any], ephemeral_public_key: bytes, challenge: bytes, possession_signature: bytes
    ) -> dict[str, Any]:
        return self._json(
            "/v1/sessions/redeem",
            {
                "ticket": ticket,
                "ephemeralPublicKey": _b64(ephemeral_public_key),
                "challenge": _b64(challenge),
                "possessionSignature": _b64(possession_signature),
            },
        )

    def renew_session(self, session_id: str, *, tenant_id: str, environment_id: str, server_id: str) -> dict[str, Any]:
        return self._json(
            f"/v1/sessions/{_segment(session_id)}/renew",
            {"tenantId": tenant_id, "environmentId": environment_id, "authoritativeServerId": server_id},
        )

    def revoke_session(
        self, session_id: str, *, tenant_id: str, environment_id: str, server_id: str, reason: str
    ) -> None:
        self._json(
            f"/v1/sessions/{_segment(session_id)}/revoke",
            {
                "tenantId": tenant_id,
                "environmentId": environment_id,
                "authoritativeServerId": server_id,
                "reason": reason,
            },
        )

    # ---- player reports ---------------------------------------------------

    def submit_player_report(
        self,
        *,
        tenant_id: str,
        game_id: str,
        environment_id: str,
        reported_subject: str,
        reporter_subject: str,
        category: str,
        match_id: str | None = None,
        description: str | None = None,
    ) -> dict[str, Any]:
        body: dict[str, Any] = {
            "tenantId": tenant_id,
            "gameId": game_id,
            "environmentId": environment_id,
            "reportedSubject": reported_subject,
            "reporterSubject": reporter_subject,
            "category": category,
        }
        if match_id is not None:
            body["matchId"] = match_id
        if description is not None:
            body["description"] = description
        return self._json("/v1/player-reports", body)

    # ---- Agent (canonical protobuf) ---------------------------------------

    def create_agent_session(self, body: bytes) -> bytes:
        return self._protobuf("/v1/agent/sessions", body)

    def exchange_agent_challenge(self, agent_session_id: str, body: bytes) -> bytes:
        return self._protobuf(f"/v1/agent/sessions/{_segment(agent_session_id)}/challenge", body)

    def submit_agent_report(self, agent_session_id: str, body: bytes) -> None:
        self._protobuf(f"/v1/agent/sessions/{_segment(agent_session_id)}/reports", body)

    def agent_health(self, agent_session_id: str, body: bytes) -> bytes:
        return self._protobuf(f"/v1/agent/sessions/{_segment(agent_session_id)}/health", body)

    def revoke_agent_session(self, agent_session_id: str, body: bytes) -> bytes:
        return self._protobuf(f"/v1/agent/sessions/{_segment(agent_session_id)}/revoke", body)

    # ---- transport --------------------------------------------------------

    def _json(self, path: str, body: dict[str, Any]) -> dict[str, Any]:
        payload = self._send(path, "application/json", json.dumps(body, separators=(",", ":")).encode())
        return json.loads(payload) if payload else {}

    def _protobuf(self, path: str, body: bytes) -> bytes:
        if not body or len(body) > 64 * 1024:
            raise ValueError("Certael binary request size is invalid")
        return self._send(path, "application/x-protobuf", body)

    def _send(self, path: str, content_type: str, body: bytes) -> bytes:
        if not path.startswith("/") or path.startswith("//"):
            raise ValueError("Certael API path must be root-relative")
        request = urllib.request.Request(
            self._base + path,
            data=body,
            method="POST",
            headers={
                "Content-Type": content_type,
                "Accept": content_type,
                "Authorization": f"Bearer {self._token()}",
            },
        )
        try:
            with self._opener.open(request, timeout=30) as response:
                return _bounded(response.read(_MAXIMUM_RESPONSE + 1), response.status)
        except urllib.error.HTTPError as error:
            payload = error.read(_MAXIMUM_RESPONSE + 1)
            reason = None
            try:
                problem = json.loads(payload)
                reason = problem.get("error") or problem.get("title")
            except (ValueError, AttributeError):
                reason = None
            raise ApiError(error.code, reason) from None


def _bounded(payload: bytes, status: int) -> bytes:
    if len(payload) > _MAXIMUM_RESPONSE:
        raise ApiError(status, "RESPONSE_TOO_LARGE")
    return payload


def _b64(value: bytes) -> str:
    return base64.b64encode(value).decode("ascii")


def _segment(value: str) -> str:
    if not value or len(value) > 256 or "/" in value or "\\" in value:
        raise ValueError("Certael API identifier is invalid")
    return urllib.parse.quote(value, safe="")
