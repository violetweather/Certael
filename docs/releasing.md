# Release process

Version 1.0.0 has [specific deployment limitations](../RELEASE-1.0.0.md).
The upgrade baseline is [0.5.0-alpha.1](platform-upgrade.md).
Check the Agent probe revision against the reviewed Agent tree and the
packaged AGENT_SOURCE_COMMIT. Keep the public download selection on
verified packages until both releases pass artifact checks.

The release workflow triggers clean native builds for Windows
MSVC, Linux x64, and macOS arm64/x64; managed and TypeScript packages; engine
adapters; installer-ready component ZIPs; SBOMs; provenance attestations;
checksums; and multi-architecture API, event-worker, analytics-worker, console,
and coordinator containers.

The release repository must configure `CERTAEL_SUITE_SIGNING_KEY_BASE64` as an
encrypted Actions secret containing one raw 32-byte Ed25519 private key encoded
with Base64, and `CERTAEL_SUITE_SIGNING_KEY_ID` as a repository variable naming
the corresponding active public key in `certael-release-keys.json`. Production
key generation, custody, rotation, revocation, expiry, and recovery require the
release-key ceremony; never use `suite generate-development-key` for a stable
release.

The server SDK job builds and tests the [standalone SDK bundle](server-sdks.md#installing-from-the-release-bundle).
It compares the tag with the Rust workspace, Java POM and Python package
versions. The normal release archive step includes the bundle in the signed
checksums and build provenance. These packages are distributed as GitHub
release assets. No registry publishing credentials are required.

## 1.0.0 promotion

The reviewed squash title is `Release Certael Core v1.0.0 (#PR)`, where
PR is the numeric pull request identifier. The Agent uses the equivalent
title with Agent in place of Core. After the main push passes CI, the
workflow checks the repository, revision, title and absence of a prior tag.
The publish job creates the tag at that exact revision with the release
after packaging. Release provenance refers to the main workflow revision.
Monitor both repositories. If publication fails, inspect the failed job
and tag status before retrying. Never move an existing release tag.

Use normal reviewed version tags for subsequent releases. Preserve the
suite signer, release trust store, checksums, attestations and Sigstore
bundles. Archive verification and OS publisher verification are separate.
Keep incomplete external assessments visible in the acceptance register.
Consumers should follow the [prebuilt installation guide](installing-prebuilt.md).
