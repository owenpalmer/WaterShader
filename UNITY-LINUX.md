# Unity 2021.3 on Ubuntu: what it took

What was needed to get Unity 2021.3.16f1 building this mod's shader bundle on Ubuntu 26.04.1 (kernel 7.0), in
December 2026. Everything lives under `/mnt/shared/SoDOff` (the root disk is nearly full). Nothing was installed
system-wide and nothing needed root.

## Why Unity, and where Wine comes in

- The game is a Windows build (Unity 2021.3.16f1, 32-bit Mono) running under Wine, drawing with D3D11 through DXVK.
  It can't compile shaders at runtime, so the shader ships precompiled in an AssetBundle. That bundle has to come
  from the same Unity version, built for `StandaloneWindows`, so the shader inside is D3D11 bytecode (which DXVK
  turns into Vulkan).
- The editor is Unity's **native Linux** build, not run under Wine. It only needs the Windows Build Support module
  added so that it can build Windows bundles.

## 1. Downloads

Version 2021.3.16f1 is changeset `4016570cf34f`. Its module list is
`https://download.unity3d.com/download_unity/4016570cf34f/unity-2021.3.16f1-linux.ini`.

| What | URL | Check |
|---|---|---|
| Editor (2.5 GB) | `https://download.unity3d.com/download_unity/4016570cf34f/LinuxEditorInstaller/Unity.tar.xz` | md5 `743d60e20d5c72f56ff516c303cf305a` |
| Windows Build Support, Mono (565 MB) | `https://download.unity3d.com/download_unity/4016570cf34f/MacEditorTargetInstaller/UnitySetup-Windows-Mono-Support-for-Editor-2021.3.16f1.pkg` | md5 `ba92b484ff5d095f458149f3189e595a` |
| Unity Hub 4.0.3 | `https://hub.unity3d.com/linux/repos/deb/pool/main/u/unity/unityhub_amd64/UnityHubSetup-4.0.3-amd64.deb` | sha256 `82715af6df49e75053b5b6755b3a67b118138ceba0fe5dbe5b19de842de975fc` |

- For this version, the Linux module list points Windows support at the **macOS** package; the Linux-style
  `LinuxEditorTargetInstaller/...tar.xz` returns 404. The macOS package holds the same files.
- The Hub AppImage links (`public-cdn.cloud.unity3d.com/hub/prod/UnityHub.AppImage`,
  `hub-dist.unity3d.com/artifacts/linux/UnityHub.AppImage`) return 404 now. The `.deb` from the Hub's apt repo works
  (the newest one is listed in `https://hub.unity3d.com/linux/repos/deb/dists/stable/main/binary-amd64/Packages`).

The files are kept in `downloads/unity-2021.3.16f1/`.

## 2. Unpack (no root)

```bash
cd /mnt/shared/SoDOff
# the editor
mkdir -p tools/unity/2021.3.16f1
tar -xJf downloads/unity-2021.3.16f1/Unity.tar.xz -C tools/unity/2021.3.16f1
# Windows support: a macOS (xar) package that 7-Zip opens; its Payload is gzip + cpio
mkdir -p downloads/unity-2021.3.16f1/winmono && cd downloads/unity-2021.3.16f1/winmono
/mnt/shared/SoDOff/tools/7zip/7zz x -y ../Windows-Mono.pkg TargetSupport.pkg.tmp/Payload
D=/mnt/shared/SoDOff/tools/unity/2021.3.16f1/Editor/Data/PlaybackEngines/WindowsStandaloneSupport
mkdir -p "$D" && cd "$D"
gzip -dc /mnt/shared/SoDOff/downloads/unity-2021.3.16f1/winmono/TargetSupport.pkg.tmp/Payload | cpio -idm --quiet
# the Hub: unpack the .deb instead of installing it
cd /mnt/shared/SoDOff && mkdir -p tools/unityhub
dpkg-deb -x downloads/unity-2021.3.16f1/UnityHubSetup-4.0.3-amd64.deb tools/unityhub
```

## 3. Fixes for a newer Ubuntu

Unity 2021.3 was made for Ubuntu 20.04/22.04. On 26.04 three things broke. All three fixes are files inside the
editor folder (`tools/unity/2021.3.16f1/Editor`), so they're gone if the editor is unpacked again.

### Missing `libxml2.so.2`

Ubuntu now ships `libxml2.so.16`. The editor binary lists `libxml2.so.2` as a dependency, so it won't start without
it, but it calls none of its functions directly, so a link to the new version is enough:

```bash
ln -s /usr/lib/x86_64-linux-gnu/libxml2.so.16 /mnt/shared/SoDOff/tools/unity/2021.3.16f1/Editor/libxml2.so.2
```

### C# compiler aborts: "No usable version of libssl was found"

Script compilation runs on the editor's bundled .NET 5.0.3 (`Editor/Data/NetCoreRuntime`). That looks for OpenSSL
1.x, but the system only has `libssl.so.3`, so every compile aborts. The fix makes the editor run its .NET tools on
the workspace's .NET (`tools/dotnet`, tested with 10.0.15) instead: rename `Editor/Data/NetCoreRuntime/dotnet` to
`dotnet.net5` and put this script in its place (`chmod +x`):

```bash
#!/bin/bash
# Unity 2021.3's bundled .NET 5 (dotnet.net5) finds no usable OpenSSL on Ubuntu 22.04+ (only libssl3), so its C#
# compiler aborts. Run Unity's .NET tools on the workspace's newer .NET instead.
# csc runs without its shared compiler server (/shared).
export DOTNET_ROLL_FORWARD=Major
args=()
for a in "$@"; do [ "$a" = /shared ] || args+=("$a"); done
exec /mnt/shared/SoDOff/tools/dotnet/dotnet "${args[@]}"
```

`DOTNET_ROLL_FORWARD=Major` lets the .NET 5 tools run on the newer runtime. Dropping `/shared` (csc's compiler
server) was tried while chasing the hang below. It didn't fix the hang; it's kept because this is the setup that
works, and it hasn't been tested without it.

### Editor hangs at "Initial Asset Database Refresh"

The editor compiles its scripts successfully, then waits forever. The build backend (`bee_backend`) never exits
when started with `--stdin-canary`: it sits idle and the editor keeps waiting for it. This is a known Unity issue
on newer Linux, and the fix is the workaround from Unity's forum
([1](https://discussions.unity.com/t/linux-editor-stuck-on-loading-because-of-bee-backend-w-workaround/854480),
[2](https://discussions.unity.com/t/bee-backend-hangs-indefinitely-after-successful-script-compilation-on-ubuntu-unity-2021-3-45f2/1731489)):
rename `Editor/Data/bee_backend` to `bee_backend_real` and put this script in its place (`chmod +x`):

```bash
#!/bin/bash
# Unity 2021.3 on newer Linux: with --stdin-canary the build backend never exits after a successful build, so the
# editor hangs at "Initial Asset Database Refresh" (known issue, forum workaround: drop the flag). The real binary is
# bee_backend_real.
args=()
for a in "$@"; do [ "$a" = --stdin-canary ] || args+=("$a"); done
exec "${0}_real" "${args[@]}"
```

Ruled out along the way: the compiler server (above), and the project being on NTFS. The project builds fine on
`/mnt/shared`.

## 4. Licence: sign in through the Hub, build in a windowed editor

Start the Hub (`tools/unityhub/usr/lib/unityhub/unityhub`), sign in to a Unity account and take a free Personal
licence. That part is done by hand in the Hub's window.

- **Batch mode doesn't work.** `Unity -batchmode`, with or without `-useHub -hubIPC`, logs
  `Access token is unavailable`, and the licensing client logs `No ULF license found`. Unity 2021.3 with account
  licensing gets its token only from the Hub, and only in a windowed editor. Activating with
  `Unity.Licensing.Client --activate-all` instead needs the account's username and password.
- **What works:** a windowed editor started with `-useHub -hubIPC -cloudEnvironment production` while the Hub is
  running and signed in. Its log then says `Serial number assigned to: "...UnityPers..."` and `Pro License: NO`.
- So `build-bundle.sh` keeps one windowed editor open on `unity/` as a build server and leaves it running (minimise
  it). `Assets/Editor/BuildBundle.cs` (`BuildServer`) watches `unity/build/request` and answers in
  `unity/build/result`. The first build takes about 50 s including the editor's start; later ones take seconds.
  `./build-bundle.sh --stop` closes it.

## Setting it up again

In order:

1. Download the files and unpack them (sections 1 and 2).
2. Add the libxml2 link and the two scripts (section 3). The `dotnet` script has the absolute path to
   `tools/dotnet`; change it if .NET is somewhere else.
3. Sign in with the Hub (section 4).
4. Run `./build-bundle.sh`. It prints `OK` with the build report and copies the bundle to `bundle/watershader`
   (about 23 KB).
