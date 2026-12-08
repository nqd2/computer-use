using ComputerUse.Core.Models;

namespace ComputerUse.Core.Abstractions;

public interface IWindowCaptureService
{
    Task<CapturedImage> CaptureWindowAsync(WindowDetails window, CancellationToken ct = default);
}
