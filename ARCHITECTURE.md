# RemoteBridge architecture

## AADesk preview.57 — public integration

The product, signed candidate identity and Windows executable are AADesk. The AA icon is separate from the AADesk wordmark. The main footer and About dialog use the embedded gold lettering. Prior identity, pairing, session and input-owner constants are deliberately stable. Existing update floor binding is preserved; new installation receipts are separate. Older notes below describe stages of the work: current rooms are tab 3, the viewer only displays FPS while connected, and negotiated video supersedes the JPEG-only stage.

## RB-UI-11 — 원격 표시와 시스템 키 (로컬 2026-12-23)

공유 중 표시하는 수치는 실제 표시한 고유 프레임 기준 2초 이동 FPS입니다. 1초 간격으로 정수 값이 바뀔 때만 하단 문구를 바꾸고 오류와 종료 안내는 보존합니다. 로그 집계는 유지합니다.

상태 입력 권한이 있는 원격 뷰어가 전경이고 입력 가능한 동안만 Windows 키와 Alt+Tab, Alt+Esc, Ctrl+Esc를 별도 처리합니다. 주입된 이벤트는 제외하며 일반 키는 기존 창 처리 경로를 따릅니다. 포커스를 잃거나 연결이 종료되면 해제합니다. 보안 데스크톱과 Ctrl+Alt+Del은 대상이 아닙니다. 실기 Windows 셸 동작은 미검증입니다.

탭 머리글은 공통 테마로 그리고 고대비에서는 기본 표시를 사용합니다. 드롭다운은 현지화된 항목을 실측하며 공유방 설정 묶음은 폭에 맞춰 줄바꿈합니다.

## RB-HYBRID-01 — Windows 영상·입력 (로컬 2026-12-23)

`tools/Build-Video.cmd artifacts/build/hybrid-1223/native`로 x64 도우미를 빌드하고 dotnet build에 `-p:VideoCodecPath=<PeerDesk.Video.dll 절대경로>`를 전달합니다. preview.51부터 도우미는 EXE 리소스에 내장합니다. 내장 SHA-256을 검증하고 %LOCALAPPDATA%/RemoteBridge/Codecs/<SHA256>/에 최초 생성한 뒤 다시 검증해 로드합니다. 실행 폴더의 외부 DLL은 사용하지 않습니다. 미포함 빌드는 JPEG로 동작합니다.

가속 캡처 v1에서 송신자가 기존 인증된 90/91 제어 메시지의 비트 4를 제안하고 수신자가 수락한 경우에만 Windows MF 동기 H.264 baseline을 사용합니다. 프레임 길이 필드 -(2000000+n)은 새 스트림, -(1000000+n)은 연속 영상입니다. 기존 양수 JPEG와 -n 무손실은 유지합니다. 송신은 원본 증명과 전송 한도를 보존하며 크기 변경·누락 뒤 참조를 재설정합니다. 수신은 최대 4개 참조 프레임을 대기시키며 복원 실패나 연속성 상실 시 94로 영상 중단을 요청합니다. 정지 화면은 크기 한도 내 무손실 보정을 시도합니다.

기본 키는 상대 IME를 따릅니다. 한글·문자 입력은 별도 로컬 입력창에서 확정한 1~16개의 일반 BMP 문자만 기존 제어 권한·입력 큐로 보냅니다. 클립보드는 사용하지 않습니다. 키 및 내용은 기록하지 않습니다. 두 PC에서 실제 IME·단축키·다중 화면 배율과 연결 성능을 별도 확인해야 합니다.

## RB-UI-10 — 설정 레이아웃과 중계 종료 판정 (로컬, 2026-12-23)

화면·편의는 화질·화면 / 연결·권한 / 확인한 상대 PC / 진단·업데이트로 구분한다. 각 페이지는 표시 폭과 폰트에 맞춰 문구를 측정하고 세로 스크롤한다. 공유방의 화질·프레임·해상도는 각각 별도 열에 둔다.

엄격한 캡처 v1 중계 수신의 첫 실패가 ConnectionReset이고 그로 인해 전송이 취소되면 정상 종료 후보로만 분류한다. 호출자 취소는 제외한다. 기존 세션에 묶인 종료 확인으로 정상 종료가 입증돼야만 오류를 해제한다. 독립 오류나 확인 실패는 숨기지 않는다.

## RB-UI-09 — minimize on connection (local, 2026-12-23)

The sharing PC minimizes the main window and the independent indicator once the monitored share is running. The taskbar title identifies view-only vs input-enabled sharing. The tray menu stops sharing, and double-click restores the indicator. Consent dialogs remain interactive. The viewer is not owned by the main window; the latter minimizes only after the first displayed frame. Restore the previous main window state on close only if minimized by this flow.

## RB-QUALITY-08 — sender and viewer diagnostics (local, 2026-12-23)

Secure Auto uses post-capture processing and upload time (not permit wait or raw capture time) with a 100 ms minimum adaptation budget. This does not change pacing, byte limits or lease validation. CaptureMetrics samples every two seconds and on level transitions, with source, captured and transmitted sizes; Quality is actual JPEG quality (0 for lossless), TargetQuality is requested. ScreenWindow and DisplayWindow report local throughput, gaps and stage p95s in bounded windows. FpsTenths is frames/s × 10, ScalePermille is displayed/received width × 1000. Sequence gaps can include coalescing or pre-send drops, not necessarily network loss. Viewer timing is local processing, not end-to-end latency. No image, user content, credentials or network identifiers are logged. Existing 3 MiB local ring retained.

## RB-FPS-07 — negotiated cadence and text fidelity (local, 2026-12-23)

The initiating ID/room request and target sharing request independently advertise X-PeerDesk-Cadence: 1. A new server requires both, stateful optimized capture v1 and an active share. Its response and strict 13-field opaque descriptor have screenCadenceVersion=1 and minFrameIntervalMs=34. The existing authenticated session context includes the exact interval. Legacy strict descriptors remain 12 fields / 100 ms; a missing or malformed extension cannot enable faster capture. Raw media limits do not change.

The secure sender still requires a fresh individual grant per capture, 250 ms from request start, with existing revocation and send guards. No extra grants are buffered. Direct floor 34 ms; relay floor 67 ms to budget both GET and POST alongside 50 ms input polling under the existing shared 60 ops/s limit. Session UI offers Auto/10/15/30 caps and Auto/720p/1080p bounds, no upscaling. These are ceilings, not guaranteed rates.

Fresh captures are compared byte-for-byte without row padding. Identical content is suppressed for up to 200 ms between sends; Auto attempts 1080p detail after stationary samples. Only negotiated encrypted frames may use a negative payload length for a standalone DEFLATE stream of exactly width × height × 3 packed BGR bytes, up to 524000 compressed bytes. Otherwise independent JPEG frames remain the fallback. The viewer reports local decode/display preparation p95, not network latency. No GPU video codec, delta dependencies or 60 FPS support in this build.

## RB-ID-05 — outbound connection readiness (local, 2026-12-22)

Target fields remain editable during local password checks. A verified device outside rooms can request access independently of its own temporary password. A click during polling waits for the lifecycle gate and rechecks identity, room epoch and target inputs. Unverified devices get registration or retry instead of a send action. Room membership still isolates ID requests.

## RB-UI-04 — navigation and actions (local, 2026-12-22)

Home (ID), connection management and rooms are tabs 1–3 respectively. Korean display copy changes preserve locale keys. SoftButton uses rounded ends and stable control names for dark-theme action colors; labels still identify actions. Rooms expose sender quality preferences, not a separate frame scheduler or a remote FPS override.

## RB-ROOM-03 — room-first client (local, 2026-12-22)

The entry form and roster share one viewport. Enter advances from name to password, then joins; creation stays explicit. The first sole remote is selected, never granted permission. Unchanged heartbeats preserve list state; a replacement device cannot inherit a selection. The sender can change quality or stop sharing from the roster. Existing consent, capture limits and server protocol remain unchanged.

Auto mode can sharpen one level after 12 healthy light capture cycles (at most 60% of interval, under 96 KB and 20 ms encode) or step down after two overloaded heavy cycles at least 175% of interval. Other observations retain 30/3 hysteresis. These are policy thresholds, not measured network performance.

## RB-ROOM-02 — direct guest rooms (local, 2026-12-22)

- Fresh PC: pinned DirectoryBootstrap → MainForm.Rooms → ControlPlaneClient.JoinGuestAsync → POST /api/v2/rooms/guest. The existing server must host this endpoint. An invalid trust anchor fails closed. The default random nickname is editable. Existing enrolled PCs retain their configured server and authenticated room path.
- Guest reservations are bounded and rate-limited per IP. RoomLobby validates before returning a memory-only bearer. Only room operations, participant sessions and media explicitly accept it. No device registry, legacy ID requests, saved guest credentials or automatic password access. Leaving or heartbeat expiry revokes sessions and removes the guest. Closing attempts a bounded leave.
- SessionSnapshotSmoke: guest pair, wrong password, legacy denial, consent, connect, leave and expiry. UiAppearanceSmoke --rooms-headless: buttons ready with pinned bootstrap, automatic nickname and no control before joining. Two-PC interactive media and deployment remain separate.

## RB-ROOM-01 — private rooms (local, 2026-12-17)

- MainForm.Rooms is the initial screen. Enroll once through the existing directory and server invitation flow. A registered PC can create or join one private room via /api/v2/rooms/enter, pulse every 10 seconds, request view/control or leave. The server closes an empty room. RoomLobby is in memory (128 rooms, 32 members each, membership expires after 45 seconds without a heartbeat). Restart closes rooms. This is not the AASystem service and uses no Wind credentials.
- RoomProfile stores an opt-in CurrentUser DPAPI blob next to settings, bound to server URL, certificate pin and device ID. Auto-rejoin checks the original random room identity and never creates a replacement. Leaving disables auto-rejoin. Nicknames are display labels only. An older server needs the new server build; legacy ID connections remain available outside rooms.
- RoomLobby derives the password verifier outside the state lock with FixedPasswordCredential and rechecks room identity under the lock. Session requests require current co-membership, are manual Pending with server-assigned roomMode, and cannot use the legacy password shortcut. Leave, removal and timeout revoke room sessions. OpaqueSessionRelay requires capture-v1 and caps permissions at 1 (view) or 3 (control subject to target policy); raw input is denied. MainForm requires the encrypted path. Automatic consent is off unless the user explicitly selects a previously verified peer for this visit. It is bound to server, device ID and peer key; it is not persisted. Disconnect existing sessions separately when changing future request settings.
- Regression: SessionSnapshotSmoke runs the real server on a pinned loopback TLS endpoint and covers refusal, cross-room isolation, access modes, leave and timeout. UiAppearanceSmoke --rooms-headless checks hidden controls, catalogs, roster and session parsing, consent and encrypted persistence. Before deploying, test two PCs with first pairing, trust removal, stop, reconnect, server restart, different DPI and both media routes. No live deployment or active-account migration is part of this change.

## RB-FRAME-02 — client relay scheduling (preview.30, 2026-12-17)

- CaptureLeaseFrameWorker previously waited for the entire relay ACK before even requesting the next proof. CaptureRelayWindow overlaps one GET with one outstanding upload, never two uploads. It waits for the negotiated cadence before each request and the worker also paces actual captures. The worker still awaits the send, checks the original request timestamp and binding before capture and retains all subsequent checks. Pre-Seal pure expiry still drops; uncertain sealed sends remain terminal. Direct mode and the cycle after a slow upload (>=125 ms) do not schedule lookahead. Cancel and drain the pending request on exit.
- Auto pressure in overlap mode uses the larger of lease plus capture/encode and upload time; serial paths use full elapsed time. This is a load estimate, not measured presentation latency. One half-size retry of the same captured bitmap at JPEG quality 30 follows exhausted Auto encodes, keeping the original identity, byte cap and proof. Fixed modes keep the existing bounds. SessionTransportClient copies ciphertext into one owned prefixed POST body; queue limits still count ciphertext.
- Desktop downscale uses HALFTONE StretchBlt over the original rectangle; on refusal use the existing full-copy fallback. This is GDI, not DXGI. Owned windows still use PrintWindow. No new server protocol or frame rate negotiation.
- Regression: PeerDesk.InputFlowSmoke --relay-window covers an offscreen readable bitmap, JPEG bounds, pacing, original proof identity, pending GET and error cleanup. Use a selected HBITMAP, not a temporary bitmap Graphics.GetHdc as source. Simulated delays do not certify a WAN. Repeat on two real machines with direct off/on, monitor offsets and mixed DPI, including concurrent typing, packet delay and shutdown. Compare p95/p99 display gaps, >250 ms gaps, input latency and server memory before rollout.

## RB-FRAME-01 — secure display and capture pacing (2026-12-17)

- Previously ViewerForm polled at 50 ms, copied even duplicate secure JPEGs and decoded on the UI thread. SecureSessionAdapter.ReceiveFrame now notifies only after validation and monotonic publication. Relay/direct wakeups coalesce in QueueFrame; PollOnce serializes decode off the UI thread and publishes the bitmap and input mapping together on the UI thread. The timer still detects terminal events and missed notifications. Only display duplicates omit JPEG bytes. Normal reads keep independent copies.
- SendFrameAsync fills one exact 28-byte header + JPEG buffer. CaptureLeaseFrameWorker feeds lease-through-upload elapsed time excluding pacing sleep to Auto. Sustained EWMA load above 125% with >96,000 bytes or >25 ms capture/encode can lower quality; promotion requires load <=100% plus existing health checks. These are tuning heuristics, not WAN results. No change to fixed modes, 100 ms frame cadence, 250 ms capture proof or input authority.
- Regression fixtures: InputFlowSmoke.LatestDisplay (1,3,2,3, duplicate copy isolation, decode lifetime), AdaptiveQualitySmoke (slow cycles and recovery), CaptureSendGuardSmoke (local TLS and direct guard). Pending: real WinForms close/resize during decode and two-machine relay/direct playback; compare unique-frame intervals p50/p95/p99, stalls >250 ms and input latency under identical motion.

## Local input-flow and appearance build (2026-10-21)

- Input flow is an authenticated extension, not a server change: encrypted control offers/ACKs90/91 and typed failure notices/ACKs92/93, bound to the sharing generation. Only acknowledged peers send channel2 binary batches. Old peers retain single-input fallback. Each batch preserves original commands/sequences/repeats, at most32 events/16KiB; decode and capacity validation complete before atomic publication. Focus loss drops only unsent input and retains an in-flight prefix before the existing releaseAll barrier.
- Viewer queue age remains750ms from original enqueue, checked again after the shared send gate immediately before Seal in batch **and** single fallback. Target input authority100ms, capture250ms, receive-age750ms, permission, generation, replay and cancel checks are unchanged. Sealed packets are never retried. Gate wait, batch count, original age, RTT and fixed failure codes are numeric/enum diagnostics; keys/text/coordinates are not logged.
- Typed input failures are best-effort and bounded; broken transport/old peers may not receive them. Independent failures and received typed reasons cannot be overwritten by a later revoke. A generic session-ended message is neutral, not proof of normal user termination.
- Main UI has Home/Sessions; ☰ opens an owned settings window retaining the original controls and handlers. Offline embedded locales:ko/en/ja/zh-CN/ru/fr/hi, Korean default; language/theme dropdowns, immediate light/dark changes, atomic cosmetic settings v2 with v1 compatibility. Identifiers, passwords, aliases and server-provided names are never translated. Fixed read-only status rendering is explicit and never repeats an owner request or credential binding.
- Product version lives in src/PeerDesk.Windows/Version.props. tools/Update-Version.ps1 is called before assembly-info generation: a changed shipped-source/resource fingerprint increments the preview counter once; unchanged rebuilds do not. A5s lock serializes parallel builds; file/product metadata and displayed version agree. BuildVersion.Display reads the assembly informational version. This does not publish GitHub releases, sign updates or change the signed-update rollback floor.

The public pre-improvement snapshot is v0.1.0-preview.2; the local build below is not a new public release. See docs/VERIFICATION.md for exact hashes, evidence and limitations.


## Components

| Project | Runtime | Responsibility |
|---|---|---|
| PeerDesk.Windows | .NET Framework4.8 / WinForms | Independent wire implementation, UI, DPAPI state, GDI capture/JPEG, viewer, Win32 input |
| PeerDesk.Server | .NET10 / ASP.NET Core | Pinned-HTTPS endpoint, registration, owner/directory features, sessions and bounded media relay |
| PeerDesk.Core | .NET10 | Server protocol models, profile validation and TLS helpers |

No RustDesk capture/codec/transport engine is integrated. `RelayUrl` is reserved profile data; implemented media uses `RendezvousUrl`.

## Trust and roles

A public profile contains Version, Name, RendezvousUrl, RelayUrl and CertificateSha256. It contains no enrollment secret. Certificate hostname, validity and exact DER SHA-256 pin are checked, redirects are disabled, and requests/responses are bounded.

The **server creator**, **server participant** and **remote-session target** are different roles. Creating a server ID does not enroll a PC or authorize capture.

- Registration requires a server invitation/join PW and issues a random10-digit PC ID plus a high-entropy bearer.
- Only a target can decide; only an initiator can connect; either participant can revoke.
- Blank PW creates manual Pending, deduplicated by pair and rate limited.
- Nonempty PW must match temporary OR fixed; wrong PW creates no session. A combined target failure budget is shared across both credential types.
- Fixed PW: PBKDF2-SHA256100k, random16-byte salt and32-byte result. Bounded KDF concurrency is outside the shared state lock; registered identity/verifier revision are rechecked before commit.
- A target app advertises a self-authenticated in-memory version1 runtime epoch (60s TTL,20s renewal). Server-generated exact-session authorization kind/revision/epoch is checked at password decision and connect.
- The target also requires its own one-shot grant bound to exact client, peer pair, server binding, session, lifecycle epoch and scope before capture. Approved/Connected snapshots alone are not sharing permission.
- The visible automatic-access option is saved before capability advertisement. OFF/close/reset invalidate pending local authority; unsupported servers fall back to manual approval.
- Fixed PW change/removal revokes related unconnected requests, not already Connected sessions. Use explicit Stop to terminate current sharing.

## Session and media lifecycle

Pending/Approved use absolute TTL. Connected uses an authenticated user-media idle TTL, renewed by consuming a new frame or real user input—not empty polls, repeated frames, upload alone or password rotation.

Sharing target opt-in negotiates stateful input1 and optional mediaOptimizationVersion1. Optimized frame cadence is at least50ms (max20fps); legacy is at least100ms. Limits remain1920x1080/512KiB per JPEG,16MP capture source,32 queued inputs and60 media requests/s per device.

Target input polls run independently at50ms. Optimized frame work may reuse a fully parsed input-lease authorization with the **original request-start clock**, never a renewed timestamp. Proof is bound to client/session/device/URL/full pin/token/monotonic credential revision/local epoch/generation; mutation-in-progress revisions are rejected. It is checked before capture and PUT. No extra fallback GETs are issued; capture attempts are paced, and consecutive expired encodes fail closed.

The server checks role/Connected/Active/generation before consuming media bodies and rechecks after awaited reads under the same lifecycle lock. Cancellation/Stop invalidate the local proof epoch; late replies cannot revive it.

JPEG structure/dimensions are validated before a single viewer decode. Same-size capture avoids an extra full-image copy. Only latest-frame storage is retained. This is not a modern streaming codec.

## Input safety

Viewer preserves key/button edges, coalesces only adjacent moves, and prioritizes release over motion. Monotonic timing avoids signed TickCount uptime failures. Stateful input includes down/up, wheel, releaseAll and holdHeartbeat.

A dedicated guard thread owns the interactive-session mutex and tracks successful injected holds only. Every new actuation needs a fresh request-start authorization of at most100ms. Heartbeat/recent-server watchdogs of750ms protect existing holds; they do not extend authorization for new input. Cleanup releases only keys/buttons owned by this guard.

Stale held-state batches fail closed. Stop cancels/releases before network join; terminal sessions cannot revive. Force-kill, OS shutdown, privilege boundaries and simultaneous physical input do not have guaranteed cleanup. OS-reserved shortcuts, secure desktop and IME composition are not bypassed.

Authenticated typed end reasons distinguish user-stopped/session-ended/error-stopped/expired. Generic409 is not assumed to be normal termination, and cleanup never disguises an earlier error as a user stop.

## Persistence

Device-registry v2 stores ID, bearer SHA-256, registration time, temporary-password generation floor and optional fixed-PW verifier/revision. v1 is accepted and migrated atomically; missing/corrupt production state fails closed. Raw bearer, temporary PW/verifier, fixed PW plaintext, sessions and runtime authority are not persisted.

On restart, identity is retained but a fresh temporary PW is required. This is **not hardware-derived identity**; deleting settings/resetting registration/OS reinstall/VM clone recovery is not guaranteed. State files use a single writer and atomic same-directory replacement, with Linux0700 parent/0600 file. Power-loss durability and administrator anti-rollback are not claimed.

A v1-only old binary cannot read v2 state. Rollback requires a matching private state backup and must account for legitimate changes since that backup.

Windows settings bind credentials to exact endpoint/pin and DPAPI CurrentUser. Remembered inputs are unverified drafts, not authority. Successful recent peers are upserted by exact URL/full pin/peer ID, capped50/64KiB; no PW/token/session ID is history.

## Candidate-only local disconnect diagnostics

Control-plane `Send` failures also record fixed operation/stage categories, elapsed/budget milliseconds, deadline versus caller cancellation, and typed HTTP/Web/socket exception facts. The timer still aborts at the original bounded deadline (maximum 10 seconds); a timer abort is displayed as a timeout, not as an unexplained user cancellation. Addresses, raw request paths, credentials and payloads are excluded. `WaitingResponse` includes connection/TLS work and does not identify an individual network subphase. ConnectionDiagnosticsSmoke covers stalled loopback, cancellation, normal/503 responses, title and log privacy; it is not a live server reachability test.

Stable component ID: `win.local-diagnostics`. This is an observation-only boundary in the unreleased candidate, not a change to the public preview's protocol or the media authorization policy.

`Program` starts `DiagnosticLog`; `MediaSharingSession` records the first observed worker error separately from the settled fatal/typed-normal result and later cleanup. Capture expiry stages and input-authorization timeout budgets carry only numeric timing snapshots. `SecureSessionAdapter` records its first underlying failure and direct/relay outcomes; `ViewerForm` and `MainForm` record viewing and cleanup/refinement events. A local random correlation links these components within one process; it is not a device/session ID and is not shared between PCs.

The fixed local log directory is `%LOCALAPPDATA%/PeerDesk/logs`. Typed enum/numeric records exclude exception message/stack text, addresses, credentials, raw device/session IDs, images, input contents, clipboard and file contents. Producers enqueue bounded events; only a background writer performs rotating file IO. Logging failure must not change authorization, exception propagation, cancellation, input cleanup or reconnect behavior. Normal/fatal classification remains owned by the original media lifecycle, never by the logger.

`InputSafety` additionally records fixed guard/body/native causes and pre-release counts/ages without re-evaluating safety predicates. Its first immutable cause is atomically published in memory before failure visibility/release, while event enqueue follows the original cleanup. Input workers name fixed throw sites and retain actual request-start timing; skipped checks are NotEvaluated. Native SendInput counts/error are captured immediately on the calling thread, with partial-call and repair results separate; Win32 values may be stale and are not authoritative causes. Input contents, key/button values, coordinates and HWNDs remain excluded. This instrumentation does not relax the 250/100/750ms policy or certify a physical two-PC fix.

Regression boundaries: preserve existing `Worker` reflection entry points, original 250ms screen/100ms input/750ms pending authority limits, proof checks before/after Seal, and first-independent-fatal precedence over cleanup/normal-close fallout. The diagnostic smoke and the affected capture/input/opaque-close fixtures verify these boundaries; running those fixtures does not certify the user's physical two-PC WAN connection.

## Security limitations

TLS terminates at the server: **screen and input are server-readable**. There is no E2E encryption, installed background service, privileged capture or UAC bypass. See [SECURITY.md](SECURITY.md) and [VERIFICATION.md](docs/VERIFICATION.md), including the unresolved intermittent single-input miss.
