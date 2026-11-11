> Product baseline update (2026-10-29): product0.1.0-beta.1 /engine2.11.1 /build2.11.1.0 /schema1. See PRODUCT_BASELINE.md. The local maintenance host and verified offline launch are now implemented; earlier foundation-only limits below are superseded for the LOCAL path. Network adapter/trusted production endpoint/key remain unconfigured. SemVer prereleases supported; installed signature/file validation occurs on status/launch/rollback before activation.

# FunSRO Bot update architecture

## Current scope

Application release: **2.11.1**, compatible native Core API family **2.11**, configuration schema **1**. Namespaces, loader DLL names, plugin identifiers and configuration serialization keys remain FunSro-compatible. This document describes implemented local update primitives, not a deployed online update service.

`FunSroUpdateStore` is the new offline foundation. The inherited upstream update coordinator remains disabled. Default upstream feed/release URLs are empty and startup checking defaults off. No production endpoint or production signing key has been invented. A future network adapter must be configured with an explicit trusted HTTPS feed AND an independently provisioned public signing key before enabling checks. Neither a downloaded key nor a SHA256 value from an unsigned feed establishes authenticity.

## Signed release contract

An exact UTF-8 JSON manifest is signed externally with **RSA-PSS / SHA256**. Verification uses a separately trusted public key; verification occurs before trusting parsed manifest fields. The manifest declares schema, product `FunSRO Bot`, product SemVer release version including prerelease identifiers, Stable/Beta channel, Core API family, configuration schema, package byte length/SHA256, per-file SHA256 values and required dependency paths. No private signing key belongs in the app, source bundle or repository.

The local implementation rejects wrong signatures, untrusted/missing keys, channel/product/schema/Core API mismatch, replay/downgrade, missing package, wrong size/hash, missing or unlisted dependencies, duplicate entries, traversal/absolute/alternate-stream paths, links and private-data package directories. Expanded archive size/file-count limits apply. Dependency hashes and the declared API family are validated; actual plugin discovery/load compatibility is additionally tested against each built release. This is not a general proof of ABI compatibility for arbitrary third-party plugins.

## Files and activation

1. Run maintenance separately, at ordinary user integrity, after disconnecting and closing all FunSRO instances using the selected data root. There is no silent elevation or service.
2. A source data root must be explicitly selected. Put the update store outside that source root, e.g. sibling per-user folders under LocalAppData, so backup cannot recursively include staging.
3. Per-instance `.instance.lock` files protect individual profiles. New instances also hold a shared `.sessions.lock` lease at their maintenance/data root. Maintenance takes an exclusive lease and retains it across backup/staging/activation, blocking new instances in that root. Legacy instance locks are checked too. The in-process Ready/Running guard is an additional defense, not a substitute for the external maintenance lease.
4. Validate the signed manifest and package before activation. Extract into a new private `transactions/<version-guid>/App` directory. Never replace running binaries or the previous installation in place.
5. Copy the selected user data to a backup and to an isolated migration snapshot; exclude runtime lock files. Source settings remain untouched. These private snapshots can contain user configuration and must remain user-private, never included in release ZIPs or diagnostics. The update store does not upload anything.
6. Schema1 uses the unchanged `.rs` configuration format. No destructive conversion is required. Future schema changes require an implemented/tested migration before broadening the accepted schema; unknown schemas currently fail closed. Migration runs against the copy only; log records contain schema/result, not configuration values.
7. Atomically replace `active.json` with a pointer selecting **both** the application and matching migrated data. Keep `active.previous.json`, old binaries and original data. History records staging/activation preparation and rollback preparation; the active pointer is the authoritative committed state. Failed pre-commit transactions stay inactive and are retained for deliberate inspection.
8. Rollback selects the previous application/data snapshot after checking that the relevant instance is stopped. Retain previous versions; no automatic deletion is implemented.

The product now includes an explicit local-maintenance host and Start-FunSRO-Update.ps1. status verifies the active signed snapshot; apply stages/backs up/activates it; rollback validates the previous signed app before switching; launch-offline revalidates exact installed files and launches the selected app with matching --user-dir and --offline. This consumes flat data roots only; select an individual instance directory for legacy User/Instances installations. Existing legacy data is never moved automatically. No production signing authority is shipped; test keys are ephemeral. The network adapter/feed is intentionally disabled. See PRODUCT_BASELINE.md for operator parameters and publisher prerequisites.

## Configuration compatibility and isolation

Fresh flat installations default to `%LOCALAPPDATA%\FunSRO Bot` for user data. Explicit `--home`, portable `App/<id>` layouts, populated legacy User/Instances and `--user-dir` keep their established paths. Existing files are not moved automatically. Each account should use its own instance/profile scope; character settings remain separated within that scope using the trusted native character name. Character path identifiers are validated. No JID is added to a public window title or configuration filename.

Keep account/character selection in native FunSro flow. Do not infer credentials or silently merge equal names across profiles/servers. Actual multiple-account live switching was not exercised by these offline tests.

## Local verification

`StableReleaseProbe` uses ephemeral RSA keys and synthetic, non-executable package contents. It tests signed activation from an older version, three preserved configuration files, bad signature/key/hash/dependencies/channel/Core API, unavailable package, failed migration without activation, open instance/application leases, connected-state rejection, prior-version retention and rollback. These fixtures contain no real account credentials. Runtime plugin discovery, combat regression and release packaging are separate checks; no game login or combat is part of updating tests.

New-instance seeding copies a whitelist of installation/UI defaults, forces automated login OFF, and never implicitly clones another instance. Character settings are cloned only with explicit `--copy-from`; credential stores, logs and links are excluded. Existing instances are not rewritten. Update snapshots are distinct: they preserve the owner’s selected existing data root privately for migration/rollback.
