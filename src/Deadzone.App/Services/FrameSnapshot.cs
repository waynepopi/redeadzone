using Deadzone.Core.Models;
using Deadzone.Core.Processing;

namespace Deadzone.App.Services;

public readonly record struct FrameSnapshot(
    ControllerState Raw,
    ControllerState Processed,
    CalibrationResult Calibration);
