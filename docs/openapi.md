# OpenAPI description

When [upgrading from 0.4.0-alpha.4 to 0.5.0-alpha.1](platform-upgrade.md), regenerate clients from the matching API revision. Check enum values, including `InReview`, against the serialized API response before switching consumers.

The Core API publishes an OpenAPI 3.1 document generated from its endpoint
definitions.

| Environment | Default |
|---|---|
| Development | On at `/openapi/v1.json` |
| Everything else | Off. Set `OpenApi:Enabled=true` to turn it on. |

The document lists routes, parameters, and request bodies. It does not grant
access: every route still requires the certificate-bound token and scopes
described in [Production operations](operations.md). Keep it off on public
listeners, or expose it only on an internal network.

## Export a copy

```bash
scripts/export-openapi.sh            # writes docs/openapi/certael-api.v1.json
```

The script starts the API in Development with in-memory stores, downloads the
document, and stops the API. Commit the exported file when the API changes so
client generators and reviewers can diff it.

## Generate a client

Any OpenAPI 3.1 generator works. For example:

```bash
npx @openapitools/openapi-generator-cli generate \
  -i docs/openapi/certael-api.v1.json -g go -o clients/go
```

Generated clients cover the REST control plane. They do not replace the server
SDKs, which implement the canonical action protocol, ticket proofs, and replay
protection.
