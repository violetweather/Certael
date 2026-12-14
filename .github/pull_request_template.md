## Change

Describe the user-visible behavior and security boundary affected.

## Verification

List exact tests and platforms exercised.

## Upgrade evidence

For changes affecting 0.5.0-alpha.1, record the starting Core 0.4.0-alpha.4
and optional Agent 0.4.0-alpha.1 versions, migrations from 025 through 028,
a preserved record, a fresh session and the rollback outcome. Mark unrelated
checks as skipped and explain why.

## Security checklist

- [ ] No client-controlled value is treated as authoritative state.
- [ ] Protocol or ABI changes include compatibility analysis and negative tests.
- [ ] Tenant predicates, redaction, size limits, and failure behavior were reviewed.
- [ ] No credential, personal data, generated build output, or local-only file is included.
- [ ] Documentation and acceptance status are accurate; no unverified 1.0 claim is introduced.
