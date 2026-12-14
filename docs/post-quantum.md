# Post-quantum protection

For [Core 0.4.0-alpha.4 to 0.5.0-alpha.1](platform-upgrade.md), keep existing
keys during the initial deployment. Verify schema 028 and every consumer
before issuing new hybrid signatures. Update the desktop Agent from 0.4.0-alpha.1
to 0.5.0-alpha.1 before requiring hybrid grants.

Certael is moving every signature and key exchange to hybrid post-quantum
cryptography. A hybrid signature holds a classical signature (ECDSA P-256 or
Ed25519) and an ML-DSA signature (FIPS 204) over the same message. A forger must
break both. This page lists what is protected today, how to turn it on, and what
is still classical.

## How hybrid signatures work

`Certael.Server.Cryptography.HybridSignature` signs
`"certael.hybrid.v1\0" || message` with ECDSA P-256 and with ML-DSA-65
(ML-DSA-87 is also accepted). The encoding is one version byte (`1`), the ECDSA
signature length (big-endian, 16 bits), the ECDSA signature, then the ML-DSA
signature. A hybrid ML-DSA-65 signature is 3,376 bytes.

- A key id with an ML-DSA half accepts **only** hybrid signatures. Removing the
  ML-DSA half, or presenting an old classical-only signature, fails.
- The ECDSA half of a hybrid signature is never a valid classical-only
  signature, because both halves sign the domain-separated message.
- A key id without an ML-DSA half keeps the original classical format, so
  existing deployments and stored artifacts keep working during the change.

## Platform requirements

ML-DSA and the hybrid `X25519MLKEM768` TLS key exchange need a crypto library
that implements them:

| Platform | ML-DSA in .NET 10 | Hybrid TLS key exchange |
|---|---|---|
| Certael container images (Alpine 3.24, OpenSSL 3.5) | Yes | Yes (OpenSSL default) |
| Linux with OpenSSL 3.5 or later | Yes | Yes |
| Windows 11, Windows Server 2025 | Yes | Depends on the Windows build |
| Ubuntu 24.04 (OpenSSL 3.0) | **No** | **No** |

The server images use Alpine for this reason. When a post-quantum key is
configured on a platform without ML-DSA, the service stops at startup with a
clear error instead of running without it.

## Turn it on

1. Make an ML-DSA-65 key pair for each signing key:

   ```bash
   certaelctl pq-key generate ticket-signing-mldsa.pem ticket-signing-mldsa.pub.pem
   ```

   The private file holds the 32-byte FIPS 204 seed in a
   `CERTAEL ML-DSA-65 PRIVATE SEED` PEM block. Keep it as secret as the ECDSA
   key. The command also prints the raw public key in base64.

2. Configure each signer and verifier:

   | Artifact | Signer setting | Verifier setting |
   |---|---|---|
   | Session tickets | `Signing:PostQuantumPrivateKeyPemPath`, or `Signing:Keys:N:PostQuantumPemPath` per key | Same key ring (the API signs and verifies) |
   | Rule packs, protection profiles, WASM rule profiles, platform-proof policies | `certaelctl rules sign <pack.yaml> <private.pem> <key-id> <out.json> <ml-dsa-private.pem>` | `ConfigurationSigning:TrustedKeys:N:PostQuantumPublicKeyPemPath` |
   | Economy and relationship profiles (API) | Signer `postQuantumKey` argument | `ConfigurationSigning:TrustedKeys:N:PostQuantumPublicKeyPemPath` |
   | Economy and relationship profiles (analytics worker) | — | `PostQuantumPublicKeyBase64` on each profile key |
   | Region transfer grants | `Coordinator:PostQuantumPrivateKeyPemPath` | Same (the coordinator signs and verifies) |

3. Require it, so a missing key stops startup instead of falling back:
   `Signing:RequirePostQuantum`, `ConfigurationSigning:RequirePostQuantum`, and
   `Coordinator:RequirePostQuantum`. The production values example sets them.

Development runs generate an ML-DSA ticket key and coordinator key
automatically when the platform supports ML-DSA.

Rolling upgrade: deploy the new version everywhere first, then add the ML-DSA
keys. Older API replicas reject hybrid tickets and hybrid configuration
signatures, because they only accept signatures up to 256 or 512 bytes.

## Transport

- Certael container images use OpenSSL 3.5, which offers the hybrid
  `X25519MLKEM768` key exchange by default in TLS 1.3 when Kestrel terminates
  TLS. Load balancers, ingress controllers, and proxies in front of Certael must
  also support it, or they negotiate a classical key exchange.
- The Go server SDK requires TLS 1.3 and Go 1.24 or later, which offers
  `X25519MLKEM768` by default.
- Other clients follow their runtime: Python and .NET use the system OpenSSL,
  and Java and Node.js depend on their versions. Check each runtime before you
  rely on post-quantum key exchange.
- PostgreSQL, Redis, NATS, and SMTP connections use their own TLS stacks.
  Keep them on private networks until those stacks negotiate hybrid key
  exchange.

## Status

| Surface | Algorithm today | Post-quantum status |
|---|---|---|
| Session bootstrap tickets | ECDSA P-256 | **Hybrid with ML-DSA-65 (opt-in, can be required)** |
| Rule packs, protection profiles, WASM rule profiles, platform-proof policies | ECDSA P-256 | **Hybrid (opt-in, can be required)** |
| Economy and relationship profiles | ECDSA P-256 | **Hybrid (opt-in)** |
| Region transfer grants | ECDSA P-256 | **Hybrid (opt-in, can be required)** |
| Server TLS in Certael images | ECDHE | **Hybrid X25519MLKEM768 available (OpenSSL 3.5)** |
| Action envelopes (per-action proofs) | Ed25519, ephemeral per session | Classical. Needs protocol v2 in every SDK and engine adapter; browsers have no ML-DSA in WebCrypto |
| Ticket redemption proof | Ed25519, ephemeral | Classical (same as action envelopes) |
| Agent launch grants, policies, build manifests and revocations | Ed25519 | [Hybrid Ed25519 and ML-DSA-65](client-integrity.md) with pinned keys |
| Agent reports | Ed25519 | Classical session signatures |
| Agent updates | Ed25519 TUF roles | [Optional separate ML-DSA-65 target signature](client-integrity.md#hybrid-agent-signing). Metadata remains classical |
| Suite release manifests | Ed25519 | [Optional Ed25519 plus ML-DSA-65 v2](suite-installer.md#hybrid-manifests) |
| Compatibility manifests | Ed25519 | Classical |
| WASM rule modules | Ed25519 | Classical |
| OIDC tokens, platform tokens, mTLS certificates, code signing | RSA / ECDSA | Classical. Depends on identity providers, platforms, and operating systems |
| Hashes, HMAC webhooks, Data Protection | SHA-256, HMAC-SHA256, AES-256 | Already quantum-resistant at 128-bit security |

Ephemeral per-session keys cannot be harvested now and broken later: an
attacker would need to break them while the session is live. Long-lived signing
keys and recorded TLS traffic carry the most risk, so they were changed first.
