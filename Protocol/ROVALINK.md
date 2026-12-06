# RovaLink protocol, version 3

RovaLink lets a phone (client) send tasks to a computer (host) running Rova on the same Wi-Fi.
Mac Rova is the reference host and iPhone Rova the reference client. Every host and client in
`Rova-Cross` must stay compatible with them. The files in `golden/` were produced by the Swift reference code.

## Roles

- **Host**: Mac Rova or Windows Rova. Advertises itself, runs a TLS server, queues jobs.
- **Client**: iPhone Rova or Android Rova. Finds the host, pairs, sends requests.

## Discovery

- DNS-SD (Bonjour/mDNS) service type `_rovalink._tcp`. The instance name is the computer's name.
- The client resolves the instance to host and port. The port is chosen by the host at random.

## Pairing

- When sharing starts the host makes a fresh self-signed certificate and a random 32-byte secret (token).
- Pairing code = base64( SHA-256(certificate DER) [32 bytes] || token [32 bytes] ), standard base64 with padding (88 characters).
- The QR code holds `rovalink://pair?n=<computer name>&c=<pairing code>`.
  - `n` is only a hint for choosing among discovered hosts. Compare it with the discovered instance name.
  - Percent-decode the values, but **never turn `+` into a space**: `+` is a real base64 character.
- Sharing lasts one hour, then the host stops and the code is void. Stopping sharing also voids it.

## Transport

- One request and one reply per TCP connection, then the connection closes.
- TLS **1.3 only**. The host presents its self-signed certificate. There is no client certificate.
- The client trusts the host only if SHA-256 of the leaf certificate (DER) equals the fingerprint in the pairing code.
  Do not verify host names or any chain. Connect to the resolved address.
- Frame: 4-byte big-endian length N, then N bytes of UTF-8 JSON. `1 <= N <= 256000`.
- Both sides give up after 8 seconds.
- The client should not use cellular. Hosts accept at most 8 simultaneous connections.

## JSON rules (Swift `Codable` output)

- Keys are camelCase exactly as below. Optional fields are **omitted** when empty, never `null`.
- `Data` values (`token`, `snapshot`) are standard base64 strings.
- UUIDs are 8-4-4-4-12 strings. Swift writes upper-case hex; accept both cases. Send upper-case.
- Enums are their string value.
- Unknown keys must be ignored. Numbers are plain JSON numbers.

## Request

| Field | Type | Notes |
|---|---|---|
| `version` | int | Must be `3`. Otherwise the host replies `error: "Update Rova on both devices."` |
| `token` | base64 | The 32-byte secret from the pairing code. Compared in constant time. A wrong token closes the connection silently. |
| `operation` | string | See below |
| `id` | UUID? | Job id, or the job to act on |
| `action` | string? | `chat`, `search`, `openApp`, `automate` |
| `prompt` | string? | Text, model name, or clear mode |

### Operations

| `operation` | Uses | Effect |
|---|---|---|
| `status` | | Returns jobs. |
| `submit` | `id`, `action`, `prompt` | Adds a job unless the id exists already (retries are safe). Limits: 12 jobs per session; `search` prompts up to 450 UTF-8 bytes, others up to 4000. `openApp` needs one of Calendar, Reminders, Notes, Calculator, Mail, Safari. `automate` needs the host owner to have switched on "Allow my phone to control this computer"; otherwise `error`. |
| `cancel` | `id` | Cancels an active job. |
| `removeJob` | `id` | Cancels the job if active, then removes it. |
| `clearJobs` | `prompt` = `finished` or `all` | Removes finished jobs, or cancels and removes everything. |
| `snapshot` | | Returns `snapshot` (JPEG, 165 000 bytes at most) of the screen or window the host owner chose to share. Omitted if none. |
| `models` | | Returns `models` and `runtime`. |
| `pullModel` | `prompt` = model name | Starts a download. Only names on the host's list. |
| `cancelModel` | `prompt` | Cancels that download. |
| `deleteModel` | `prompt` | Deletes an installed model. |

Concurrency on the host: one `chat` and one `automate` at a time, up to two `search` jobs. Extra jobs wait as `queued`.

## Reply

| Field | Type | Notes |
|---|---|---|
| `revision` | int | Increases with every reply. Ignore a reply with a lower revision than one already shown. |
| `jobs` | [Job] | Always present (may be empty) |
| `error` | string? | When present the request failed |
| `snapshot` | base64? | JPEG |
| `models` | [ModelInfo]? | Only for model operations |
| `runtime` | RuntimeInfo? | Only for model operations |
| `allowsControl` | bool? | Whether `automate` is currently allowed |

### Job

`id`, `action`, `prompt`, `state`, `result`.
`state` is `queued`, `awaitingApproval`, `running`, `complete`, `failed` or `cancelled`.
A job is *active* while `queued`, `awaitingApproval` or `running`.
For `chat` the `result` grows as the host streams (3000 characters at most).
For `automate` the `result` is replaced each time with the latest step list (3500 characters at most).

### ModelInfo

`name`, `role`, `installed`, `bytes`, and optional `progress` (0 to 1 while downloading), `busy`, `error`, `details`,
`modified`, `digest`, `builtIn`, `fit`, `fitNote`, `custom`.

### RuntimeInfo

`macName`, `version`, `running`, `endpoint`, `modelsPath`, `modelsBytes`, `freeBytes`, `note`.

## Security rules every implementation keeps

- The host starts nothing that controls the computer unless its owner switched the control option on, per sharing session.
- Sending, deleting, buying or changing settings still asks on the host.
- Screen sharing is chosen by the owner and stops when sharing stops, the screen sleeps or the session ends.
- Treat everything in `result` as untrusted text.

## Golden files

`golden/*.json` are exact Swift encodings. A conforming implementation must decode each one and re-encode
an equal value. `golden/pairing.txt` holds a pairing code (line 1) and its QR link (line 2).
