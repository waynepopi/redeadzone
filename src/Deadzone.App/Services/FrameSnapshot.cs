using Deadzone.Core.Models;
using Deadzone.Core.Processing;

namespace Deadzone.App.Services;

public sealed record FrameSnapshot(
    ControllerState Raw,
    ControllerState Processed,
    CalibrationResult Calibration);
