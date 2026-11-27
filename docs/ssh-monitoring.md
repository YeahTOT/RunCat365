# SSH server monitoring (Windows x64 preview)

1. Install the Windows OpenSSH Client optional feature if needed.
2. In PowerShell, establish the SSH connection using the same alias (or username, host and port) that you intend to save. Verify the host fingerprint with your server administrator and use a key or ssh-agent. The app never accepts a key automatically, disables prompts, and does not store server passwords or private keys.
3. Right-click the cat → **Remote servers** → **Manage SSH servers**. Enter a display name and SSH alias or hostname/IP. Leave user and port blank if provided by your SSH configuration. Use **Test connection**, then **Add / update** and **Save profiles**.
4. Select the server from the tray menu. Only the selected server is polled. The cat runs in proportion to the remote CPU and the menu also shows memory, root filesystem, uptime, sample time and NVIDIA GPU details when available. Choose **This PC** to return to local monitoring.
5. **Offline** means a sample or connection failed, not necessarily that the server itself is down. The cat stops, stale values are cleared, and the app retries (with backoff). No daemon, package installation, or sudo is needed on Ubuntu.

Profiles only store names, connection destinations and selection under the current Windows user's local application data. They are never checked into the repository. The fixed probe reads Linux /proc files and uses df and optional nvidia-smi.

Build from source with .NET 9 and the Windows 26100 SDK targeting pack, or run the fork's SSH preview workflow. Use the original project's Apache-2.0 license terms when redistributing.

## Monitor selected GPUs

Open **Manage SSH servers** and select a profile. **Test connection** lists the host's NVIDIA GPUs. Turn off **Show all GPUs** and check the cards to display, then save. Each profile remembers its own GPU selection by NVIDIA UUID, while the menu displays the GPU's current index from nvidia-smi. Older profiles keep showing all GPUs and animating from CPU load until changed.

**Animate using average selected GPU utilization** affects only that remote profile. It uses the arithmetic mean of the selected GPUs that report a current utilization sample, not VRAM usage. A valid 0% sample counts; a missing sample does not. Showing all GPUs uses all currently reporting GPUs. If none of the selected cards returns a sample, the cat pauses and the tooltip says GPU unavailable; it does not silently switch to CPU or an unselected card.
