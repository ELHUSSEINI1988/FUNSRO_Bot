# Security policy

FunSRO Bot is a local, client-attached desktop application. It has no server component, no
telemetry and no network listener. This document describes what the program stores, how it protects
it, and what is still the user's responsibility.

> The short version: **the bot never needs your account password over the network, and it never
> sends anything by itself — but your user directory is still private data. Do not publish it, do not
> commit it, and do not copy it between Windows accounts.**

---

## Reporting a vulnerability

Please **do not open a public issue** for a security problem.

- Use GitHub's **Report a vulnerability** (Security → Advisories) on this repository, or
- contact the maintainer privately and include:
  - affected version (`version.json` → `version` / `productVersion`),
  - Windows edition and whether the process was elevated,
  - the exact steps and the smallest file/log that shows the problem.

Never attach an `autologin.data`, a full `User/` or `Instances/` directory, or a log with character
names to a report. Redact first.

| Version | Supported |
|---|---|
| The latest `productVersion` in `version.json` | Yes |
| Any older build | Best effort only |

---

## What is stored, and where

Everything lives under the application directory the user chose:

| Path | Content | Protection |
|---|---|---|
| `User/<profile>/autologin.data` | Saved account entries (account name, password, secondary password, server, channel) | Windows DPAPI, see below |
| `User/<profile>/<name>.rs` | Profile/character configuration | **Plain text** (see below) |
| `User/Instances/<name>/…` | Per-instance copy of the above | Same as above |
| `User/Logs/…` | Chat, combat, navigation and diagnostic logs | **Plain text** |
| `active.json`, `transactions/…` | Local update state and per-file hashes | Plain text, no secrets |

The directory itself is restricted on first start: the inherited permissions are removed and full
control is granted to the account that runs the bot, `SYSTEM` and the local administrators, so the
other local accounts of the machine cannot read the profiles, the account store or the logs. The
rule is applied on the machine that runs the bot — never inside a release package, where a foreign
account identifier would lock the real user out — is idempotent, keeps rules the owner added by
hand, and is skipped for network shares and file systems without ACL support. When it cannot be
applied the directory keeps its inherited permissions and the reason is written to the log.

### Account store (`autologin.data`)

Since the account-store migration, new files are written as:

```
"FSP1" || CryptProtectData(JSON(accounts), entropy = "FunSRO.Bot/AccountStore/v1")
```

- The key is derived by **Windows DPAPI** from the current Windows account. The file cannot be
  decrypted by another Windows user on the same machine, or by the same user on another machine.
- `CRYPTPROTECT_UI_FORBIDDEN` is set, so a background start can never show a Windows prompt.
- Application entropy binds the blob to this product version family; another program running as the
  same user cannot silently reuse it.
- Files without the `FSP1` marker are **legacy default-key Blowfish**. They are read for
  compatibility and are rewritten with DPAPI on the first successful load. The legacy format has a
  hard-coded key and must be treated as obfuscation, not encryption.
- Saves are written to `autologin.data.tmp` and moved over the original, so an interrupted write
  cannot truncate the store.

Consequences you must plan for:

1. **Copying a profile to another PC loses the saved accounts.** The bot logs
   `Cannot decrypt '…'. The file belongs to another Windows account or machine.` and loads zero
   accounts; it does not delete the file. Re-enter the password on the new machine.
2. A Windows account with an empty or trivially guessable password still weakens DPAPI. Use a real
   Windows password and full-disk encryption.
3. Anyone who can run code **as your Windows user** can ask DPAPI to decrypt the file. That is true
   of every DPAPI-based store (browsers included). The protection is against file copying and other
   users, not against malware in your own session.

`FunSro.General.EnableAutomatedLogin` defaults to `False` in the shipped profile; saved credentials
are only used when you enable automatic login.

### Profile files (`.rs`) are plain text

`User/<profile>/<name>.rs` is a `FunSro.Key{Value}` text file. It contains the game directory, client
type, language, botbase, training area, and general settings. It does **not** contain account
passwords, but it does contain your local paths and the character's routine. Treat it as private:

- it is excluded from `.gitignore`-based commits only where the profile lives outside a tracked
  template; `profiles/ExpBase` is a credential-free template and is safe to track,
- never paste a real `.rs` into an issue, a screenshot or a support message without redacting the
  paths.

### Logs

Logs record character names, server names, map coordinates and in-game chat. They are plain text
under `User/Logs`. Redact before sharing, and delete them when they are no longer needed.
`Build/User`, `Instances/`, `Logs/` and `Diagnostics/` are ignored by Git and must never be
distributed with a release.

---

## Updates

The in-app network updater is **intentionally disabled** in this fork: the menu entry and the
network feed are not connected, and `FunSroUpdateStore.NetworkEnabled` is `false`. Updates are
applied from a local, signed package by a separate maintenance run.

When an update *is* applied, the local store enforces all of the following **before** any file is
extracted:

1. The process must not be elevated, the game must not be ready and no bot may be running.
2. Every instance lock must be acquirable, and no path may be (or contain) a reparse point / symlink.
3. The manifest must verify as **RSA-PSS / SHA-256** against the configured trusted public key.
4. `Product`, `Channel`, `CoreApi` and `ConfigSchema` must match the running build.
5. The product version must be strictly newer than both the running version and the installed
   version (no downgrade, no replay).
6. `PackageBytes` must match, be non-zero and be at most 256 MiB; the package SHA-256 must match.
7. Each archive entry must be listed in `manifest.Files` with a matching SHA-256, must not be a
   duplicate, must not be a symlink, and must not be under `User/`, `Instances/`, `Logs/`,
   `Diagnostics/` or `update/`.
8. Expansion is capped at 512 MiB / 10 000 entries; every `RequiredFiles` entry must be present.

User data is copied to `Backup/` and migrated to `User/` inside the same transaction, and the
pointer swap is atomic (`active.next.json` → `active.previous.json`). If anything fails, the old
pointer is still in place.

The public key is a build input, not a secret. The **private** key must never be committed, stored
in CI variables that a pull request can read, or kept on a machine that runs the bot. If a key is
suspected to be compromised, publish a new key and a new release; there is no revocation channel.

---

## Network behaviour

- The bot connects to the game through the local proxy and speaks the game's own protocol.
- **Nothing is sent automatically at start-up.** The update check returns before any socket is
  opened because `ForkUpdatesEnabled` is `false`; the same is true of `FunSroUpdateStore`.
- The client signature list used before injecting `Client.Library.dll` is now read from
  `client-signatures.cfg` next to the executable, with a reviewed built-in fallback. It used to be
  downloaded from a third-party repository on every start, which let that repository decide which
  bytes were patched into the game process.
- These features only touch the network when the user opens them:

  | Feature | Destination |
  |---|---|
  | **Plugin Manager → store** | `raw.githubusercontent.com/sdclowen/rsbot-plugins` (repository index and plugin DLLs) |
  | **Donate** dialog | `wripad.com`, `buymeacoffee.com`, `github.com/sponsors`, `patreon.com` (external browser) |
  | JSRO login helper | `customer.gamecom.jp`, `silkroad.gamecom.jp` |
  | RuSro login helper | `launcherbff.ru.4game.com` |

  Treat downloaded plugins as executable code: they run inside the bot process with the same rights
  as the bot itself.
- No telemetry, crash reporting, analytics or account data is uploaded anywhere.
- The offline acceptance script (`tools/funsro/Test-Offline.ps1`) builds and runs a probe locally
  and does not contact the internet.

---

## Third-party components

The cipher, archive reader and native loader are vendored under `Library/`; authorship and licences
are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). The protocol `Blowfish` type is a
thin subclass of the single audited implementation in `FunSro.FileSystem`, so a cipher fix only has
to be made in one place.

---

## What this project cannot protect you from

- A game server that considers automation a violation of its terms of service. That is a policy
  question, not a software one; see the disclaimer in [README.md](README.md).
- Malware already running as your Windows user.
- A modified `FunSro.exe` or `Client.Library.dll` that you were given by a third party. Download only
  from a source you trust and compare the hash you were given with the file you have.
