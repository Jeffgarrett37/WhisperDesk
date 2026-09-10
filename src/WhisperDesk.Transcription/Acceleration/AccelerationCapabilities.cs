namespace WhisperDesk.Transcription.Acceleration;

public sealed record AccelerationCapabilities(
    bool VulkanAvailable,
    string? VulkanLoaderVersion,
    bool CudaToolkitAvailable,
    bool CudaPackInstalled,
    ComputeBackend SelectedBackend,
    string RuntimeInfo,
    string? DeviceDescription);
