# Monitor a remote Ubuntu server from Windows

1. Install the Windows OpenSSH Client optional feature if needed.
2. In PowerShell, establish the SSH connection using the same alias (or username, host and port) that you intend to save. Verify the host fingerprint with your server administrator and use a key or ssh-agent. The app never accepts a key automatically, disables prompts, and does not store server passwords or private keys.
3. Right-click the cat → **Remote servers** → **Manage SSH servers**. Enter a display name and SSH alias or hostname/IP. Leave user and port blank if provided by your SSH configuration. Use **Test connection**, then **Add / update** and **Save profiles**.
4. Select the server from the tray menu. Only the selected server is polled. The cat runs in proportion to the remote CPU and the menu also shows memory, root filesystem, uptime, sample time and NVIDIA GPU details when available. Choose **This PC** to return to local monitoring.
5. **Offline** means a sample or connection failed, not necessarily that the server itself is down. The cat stops, stale values are cleared, and the app retries (with backoff). No daemon, package installation, or sudo is needed on Ubuntu.

Profiles only store names, connection destinations and selection under the current Windows user's local application data. They are never checked into the repository. The fixed probe reads Linux /proc files and uses df and optional nvidia-smi.

## Developer verification

Run the deterministic profile, localization and telemetry tests with `dotnet run --project tests/RemoteProbe`. On a Windows test desktop, launch RunCat, add two disposable SSH profiles, switch between them, disconnect one and check that old metrics disappear, then restore connectivity and select **This PC**. Verify the menu and dialog in both Windows color modes. In a Store-packaged test build, repeat the connection using the existing package identity and the Windows OpenSSH Client; a portable build does not verify that deployment path.
