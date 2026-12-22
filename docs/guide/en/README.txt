AADesk  |  v0.1.0-preview.60  |  English

Remote desktop and screen sharing for Windows

Preview release. Only connect to computers you own or have explicit permission to control.

Download for Windows  ·  AADesk.exe
https://github.com/BC-0217/AADesk/releases/download/v0.1.0-preview.60/AADesk.exe

Release notes  ·  Verify your download
https://github.com/BC-0217/AADesk/releases/tag/v0.1.0-preview.60

Compare the SHA-256 hash of your downloaded file with the checksum list before running it.
Get-FileHash .\AADesk.exe -Algorithm SHA256
https://github.com/BC-0217/AADesk/releases/download/v0.1.0-preview.60/SHA256SUMS.txt

──────────────────────────────
Getting started

Run the same version on both Windows PCs. You need .NET Framework 4.8. The codec is included. Do not download a separate DLL or send your personal settings to anyone.

The application starts in Korean by default. Open the menu in the upper right, select Settings, then choose your language. The seven interface languages work offline.

☰ → 설정 → 언어
☰ → Settings → Language

──────────────────────────────
Join a room without registering a PC

Rooms → Create room / Join room

Open the third tab. Enter a nickname, room name and password (8 to 128 characters). Create the room on one PC. On the other PC, join with the same room name and password.

View Screen / Remote control

Select a participant. Request screen viewing or remote control. Joining a room does not grant permission to control another computer.

Check the requested permissions. On the first connection, compare the security codes on both PCs using a separate trusted channel before approving.

Guest access requires a compatible server. Guest credentials are temporary and cannot be used to manage the server. Leaving the room ends the associated sessions.

──────────────────────────────
Connect using a PC ID

Ask the server owner for the server ID and password. Enter them in the server settings to register each PC. These credentials are different from the PC ID and password.

On the home tab, enter the ID of the other PC. Leave the PC password blank to request approval. An incorrect password is rejected.

Automatic access is enabled by default for PC ID connections. Someone who knows your temporary or fixed PC password can control this computer without a confirmation prompt while the application is running. Disable automatic access in the PC access settings to require approval.

──────────────────────────────
Stop Screen Sharing

Changing a password does not end an active session. Use the stop sharing button or the system tray menu on the sharing PC. You can also close the viewer.

──────────────────────────────
What changed since the previous public preview?

• The application has a new name, a gold wordmark and an About dialog with the exact version and developer. Older releases keep their original names.

• Private rooms now support temporary guests, participant lists, separate viewing and control requests, and optional approval for a verified peer during the current visit only.

• Display settings now group quality, resolution, frame rate, permissions, trusted computers and diagnostics. Tabs, buttons and drop-down lists adapt to the theme and text size.

• When a session starts, the main window minimizes. The sharing indicator is still accessible from the taskbar and system tray. During normal viewing, the footer shows only the frame rate.

• On compatible 64-bit Windows PCs, moving images can use H.264. Still images can be refined without loss when they fit the size limit. JPEG is used as a fallback.

• The maximum frame rate is a limit, not a guarantee. The direct connection allows shorter frame intervals than the relay. Actual performance depends on both computers and the network.

• Mouse coordinates and left and right modifier keys are handled more precisely. While the viewer has focus and control is authorized, it can forward the Windows key and certain system shortcuts. Switch away from the viewer to use local shortcuts.

• For Korean text, use the separate text input dialog to compose up to 16 characters locally. Ordinary keystrokes still depend on the input method on the remote computer.

• Diagnostics now report timing and quality without recording screen contents or typed text. A connection reset is not treated as a normal end unless the server confirms it.

──────────────────────────────
Server operators

The Linux server package is for administrators only. It requires the ASP.NET Core 10 runtime. Back up your configuration, certificates and state before upgrading. Restarting the server closes sessions and clears rooms.

The client does not install a server or provide guaranteed access to a public relay. The Windows application is not a system service and cannot bypass the secure desktop.

Server setup
https://github.com/BC-0217/AADesk/blob/main/docs/SERVER_SETUP.md

Test results and known limitations
https://github.com/BC-0217/AADesk/blob/main/docs/VERIFICATION.md

Full technical notes
https://github.com/BC-0217/AADesk/blob/main/docs/RELEASE_NOTES_v0.1.0-preview.60.md

This guide was translated using DeepL. The application does not need a translation API key.
