# Transcription Acceleration

WhisperDesk runs Whisper locally, post-recording only. Acceleration never changes that: no
backend is loaded while capture is preparing, recording, or stopping, and no audio or transcript
text is ever written to a log.

## Backends

| Backend | Ships in | Notes |
| --- | --- | --- |
| CPU | Installer (`Whisper.net.Runtime` 1.9.1) | Always present; the guaranteed fallback. |
| Vulkan | Installer (`Whisper.net.Runtime.Vulkan` 1.9.1) | Loads on any machine with a Vulkan 1.1+ loader (`%SystemRoot%\System32\vulkan-1.dll`). |
| CUDA 13 | Optional in-app download | NVIDIA only. Needs the CUDA Toolkit 13.0.1+ installed on the machine; the pack ships the whisper.cpp CUDA natives but not `cudart`/`cublas`. |

`ComputeBackend` is persisted to `settings.json` as a string (`Auto`, `Cuda`, `Vulkan`, `Cpu`).
It maps to a single `RuntimeOptions.RuntimeLibraryOrder`:

- `Auto` → `[Cuda, Vulkan, Cpu]`
- `Cuda` → `[Cuda, Cpu]` (the Whisper.net compatibility check still demotes to CPU when `cudart64_13` is absent)
- `Vulkan` → `[Vulkan, Cpu]`
- `Cpu` → `[Cpu]`

### The backend is chosen once per process

`WhisperAccelerationManager.Configure` runs exactly once, from `App.OnStartup`, after settings
load and before the first `WhisperFactory`. `RuntimeOptions` is process-wide and the loaded
library sticks after the first factory, so **changing the backend needs an app restart**. The
settings screen states this.

### Thread count

`configured > 0` wins; otherwise `Math.Clamp(Environment.ProcessorCount / 3, 4, 8)`. On the
reference machine (i7-13700H, 20 logical) this is 6, matching the P-core count; whisper.cpp
scales poorly past the P-core count on hybrid Intel. `0` in settings means auto.

### Vulkan device index

A machine with a discrete GPU **and** an integrated GPU exposes two Vulkan adapters, and
`GpuDevice = 0` is not guaranteed to be the discrete one. The GPU device index is user-settable
in **Settings → Acceleration**.

## Optional CUDA 13 pack

The pack is downloaded from nuget.org into `%LOCALAPPDATA%\WhisperDesk\Runtimes` and extracted to
`%LOCALAPPDATA%\WhisperDesk\Runtimes\runtimes\cuda\win-x64\`. When the five natives are present,
`Configure` sets `RuntimeOptions.LibraryPath` to a sentinel path in that tree so the loader
probes it first (`NativeLibraryLoader` only reads the directory name).

Download safety:

- The nupkg is streamed to `cuda.nupkg.part` and verified against a **pinned SHA-256** before anything is extracted.
- Only `build/win-x64/{whisper,ggml-whisper,ggml-base-whisper,ggml-cpu-whisper,ggml-cuda-whisper}.dll` entries are extracted.
- Any path-traversal entry, any non-allowlisted `build/win-x64/` entry, any duplicate, or a hash mismatch aborts the install and deletes the partial download.
- Extraction lands in a `.part` directory that is moved into place only after all five files are present.

If the CUDA Toolkit is missing the UI says so plainly
("CUDA Toolkit 13.0.1+ not detected — using Vulkan") rather than silently downgrading.

### Regenerating the pinned hash

The pinned version (`CudaAccelerationPackManager.PinnedPackVersion`) must equal the `Whisper.net`
version in `Directory.Packages.props`; a test enforces this. When Whisper.net is bumped, refetch
and rehash the matching `whisper.net.runtime.cuda.windows` nupkg:

```powershell
$version = ([xml](Get-Content Directory.Packages.props)).Project.ItemGroup.PackageVersion |
    Where-Object { $_.Include -eq 'Whisper.net' } | ForEach-Object { $_.Version }
$url = "https://api.nuget.org/v3-flatcontainer/whisper.net.runtime.cuda.windows/$version/whisper.net.runtime.cuda.windows.$version.nupkg"
Invoke-WebRequest -Uri $url -OutFile cuda.nupkg
(Get-FileHash cuda.nupkg -Algorithm SHA256).Hash.ToLowerInvariant()
```

Paste the result into `CudaAccelerationPackManager.PinnedPackSha256`.

Pinned for Whisper.net 1.9.1:
`3b765c9690c114825af1e9fd48e8f2e6f8b798c314d29e27e09640da479dfceb`
(`whisper.net.runtime.cuda.windows.1.9.1.nupkg`, 142,586,522 bytes).

## Native log bridge

`WhisperNativeLogBridge` attaches around factory creation only and detaches before
`ProcessAsync`. It forwards only lines beginning with a backend/device prefix
(`ggml_vulkan`, `ggml_cuda`, `whisper_backend`, or a `*load time*` line). whisper.cpp emits
decoded text at higher verbosity, and `AGENTS.md` forbids transcript text in logs, so this
filter is a hard requirement.
