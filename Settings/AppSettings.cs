using Donutz_VR_HUD.Models;

namespace Donutz_VR_HUD.Settings
{
    /// <summary>Serializable snapshot of a single <see cref="OverlayPanel"/>.</summary>
    public sealed class PanelSettings
    {
        public string Name { get; set; } = "Panel";
        public bool IsEnabled { get; set; } = true;
        public bool OnlyShowInCar { get; set; }
        public PanelSourceType SourceType { get; set; } = PanelSourceType.WebDashboard;
        public bool SystemShowFrameTiming { get; set; }
        public long WindowHandle { get; set; }
        public string WindowTitle { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;

        public float PositionX { get; set; }
        public float PositionY { get; set; }
        public float PositionZ { get; set; } = -1.0f;

        public float PitchDeg { get; set; }
        public float YawDeg { get; set; }
        public float RollDeg { get; set; }

        public float WidthMeters { get; set; } = 0.4f;
        public float HeightMeters { get; set; } = 0.3f;

        /// <summary>Defaults to false (cockpit-fixed) for backward compatibility with older saved settings.</summary>
        public bool HeadLocked { get; set; }

        /// <summary>Defaults to false (alpha-blended/transparent) for backward compatibility with older saved settings.</summary>
        public bool OpaqueBackground { get; set; }

        /// <summary>If true, the panel's position/rotation/scale controls are locked in the UI to prevent accidental edits.</summary>
        public bool IsLocked { get; set; }

        public string ImagePath { get; set; } = string.Empty;
        public string VisorColor { get; set; } = "#000000";
        public float VisorOpacity { get; set; } = 0.68f;
        public string VisorEndColor { get; set; } = "#1A1A26";
        public float VisorEndOpacity { get; set; } = 0.2f;
        public float VisorCoverage { get; set; } = 0.58f;
        public float VisorCurve { get; set; }
        public float VisorScratches { get; set; } = 0.03f;
        public float VisorDirt { get; set; }
        public float VisorBubbles { get; set; } = 0.05f;
        public int VisorSeed { get; set; } = 1;
        public float VisorOffsetX { get; set; }
        public float VisorOffsetY { get; set; } = -0.10f;
        public float VisorOffsetZ { get; set; } = 0.24f;
        public float VisorSize { get; set; } = 2.85f;
        public string VisorText { get; set; } = "DONUTZ";
        public string VisorTextColor { get; set; } = "#FFFFFF";
        public float VisorTextOpacity { get; set; } = 0.09f;
        public float VisorTextSize { get; set; } = 1f;
        public float VisorTextBlur { get; set; } = 0.32f;
        public float VisorOpenAngle { get; set; } = 59f;
        public float VisorEdgeCurve { get; set; } = 0.18f;
        public string VisorTextFont { get; set; } = "Bahnschrift";
        public bool VisorTextBold { get; set; } = true;
        public bool VisorTextItalic { get; set; } = true;

        public bool HousingEnabled { get; set; }
        public float HousingBezelWidthMm { get; set; } = 12f;
        public float? HousingBezelTopMm { get; set; }
        public float? HousingBezelBottomMm { get; set; }
        public float? HousingBezelLeftMm { get; set; }
        public float? HousingBezelRightMm { get; set; }
        public string HousingLogoPath { get; set; } = string.Empty;
        public HousingLogoPosition HousingLogoPosition { get; set; }
        public float HousingLogoWidthMm { get; set; } = 40f;
        public float HousingDepthMm { get; set; } = 25f;
        public float HousingDisplayRecessMm { get; set; } = 3f;
        public string HousingColor { get; set; } = "#202022";
        public float HousingRoughness { get; set; } = 0.6f;
        public float HousingMetallic { get; set; }
        public float HousingCornerRadiusMm { get; set; } = 4f;
        public HousingRenderMode HousingRenderMode { get; set; } = HousingRenderMode.DisplayPlaneStereo;
        public float HousingRenderScale { get; set; } = 1f;
        public bool HousingMotionEnabled { get; set; }
        public float HousingMotionStrength { get; set; } = 0.35f;
        public string HousingProfileName { get; set; } = HousingProfile.DefaultName;
        public bool HousingLedsEnabled { get; set; }
        public HousingLedShape HousingLedShape { get; set; } = HousingLedShape.Round;
        public float HousingLedSize { get; set; } = 1f;
        public int HousingLedCount { get; set; } = 16;
        public int HousingLedStart { get; set; } = 1;
        public float HousingLedBrightness { get; set; } = 0.6f;
        public float HousingLedWidth { get; set; } = 0.8f;
        public bool HousingLedReverse { get; set; }
        public bool HousingLedTopEnabled { get; set; } = true;
        public bool HousingLedBottomEnabled { get; set; }
        public int HousingLedBottomCount { get; set; } = 16;
        public int HousingLedBottomStart { get; set; } = 17;
        public bool HousingLedBottomReverse { get; set; }
        public bool HousingLedLeftEnabled { get; set; }
        public int HousingLedLeftCount { get; set; } = 8;
        public int HousingLedLeftStart { get; set; } = 33;
        public bool HousingLedLeftReverse { get; set; }
        public bool HousingLedRightEnabled { get; set; }
        public int HousingLedRightCount { get; set; } = 8;
        public int HousingLedRightStart { get; set; } = 41;
        public bool HousingLedRightReverse { get; set; }

        public static PanelSettings FromPanel(OverlayPanel panel) => new()
        {
            ImagePath = panel.ImagePath,
            VisorColor = panel.VisorColor,
            VisorOpacity = panel.VisorOpacity,
            VisorEndColor = panel.VisorEndColor,
            VisorEndOpacity = panel.VisorEndOpacity,
            VisorCoverage = panel.VisorCoverage,
            VisorCurve = panel.VisorCurve,
            VisorScratches = panel.VisorScratches,
            VisorDirt = panel.VisorDirt,
            VisorBubbles = panel.VisorBubbles,
            VisorSeed = panel.VisorSeed,
            VisorOffsetX = panel.VisorOffsetX,
            VisorOffsetY = panel.VisorOffsetY,
            VisorOffsetZ = panel.VisorOffsetZ,
            VisorSize = panel.VisorSize,
            VisorText = panel.VisorText,
            VisorTextColor = panel.VisorTextColor,
            VisorTextOpacity = panel.VisorTextOpacity,
            VisorTextSize = panel.VisorTextSize,
            VisorTextBlur = panel.VisorTextBlur,
            VisorOpenAngle = panel.VisorOpenAngle,
            VisorEdgeCurve = panel.VisorEdgeCurve,
            VisorTextFont = panel.VisorTextFont,
            VisorTextBold = panel.VisorTextBold,
            VisorTextItalic = panel.VisorTextItalic,
            HousingEnabled = panel.HousingEnabled,
            HousingBezelWidthMm = panel.HousingBezelWidthMm,
            HousingBezelTopMm = panel.HousingBezelTopMm,
            HousingBezelBottomMm = panel.HousingBezelBottomMm,
            HousingBezelLeftMm = panel.HousingBezelLeftMm,
            HousingBezelRightMm = panel.HousingBezelRightMm,
            HousingLogoPath = panel.HousingLogoPath,
            HousingLogoPosition = panel.HousingLogoPosition,
            HousingLogoWidthMm = panel.HousingLogoWidthMm,
            HousingDepthMm = panel.HousingDepthMm,
            HousingDisplayRecessMm = panel.HousingDisplayRecessMm,
            HousingColor = panel.HousingColor,
            HousingRoughness = panel.HousingRoughness,
            HousingMetallic = panel.HousingMetallic,
            HousingCornerRadiusMm = panel.HousingCornerRadiusMm,
            HousingRenderMode = panel.HousingRenderMode,
            HousingRenderScale = panel.HousingRenderScale,
            HousingMotionEnabled = panel.HousingMotionEnabled,
            HousingMotionStrength = panel.HousingMotionStrength,
            HousingProfileName = panel.HousingProfileName,
            HousingLedsEnabled = panel.HousingLedsEnabled,
            HousingLedShape = panel.HousingLedShape,
            HousingLedSize = panel.HousingLedSize,
            HousingLedCount = panel.HousingLedCount,
            HousingLedStart = panel.HousingLedStart,
            HousingLedBrightness = panel.HousingLedBrightness,
            HousingLedWidth = panel.HousingLedWidth,
            HousingLedReverse = panel.HousingLedReverse,
            HousingLedTopEnabled = panel.HousingLedTopEnabled,
            HousingLedBottomEnabled = panel.HousingLedBottomEnabled,
            HousingLedBottomCount = panel.HousingLedBottomCount,
            HousingLedBottomStart = panel.HousingLedBottomStart,
            HousingLedBottomReverse = panel.HousingLedBottomReverse,
            HousingLedLeftEnabled = panel.HousingLedLeftEnabled,
            HousingLedLeftCount = panel.HousingLedLeftCount,
            HousingLedLeftStart = panel.HousingLedLeftStart,
            HousingLedLeftReverse = panel.HousingLedLeftReverse,
            HousingLedRightEnabled = panel.HousingLedRightEnabled,
            HousingLedRightCount = panel.HousingLedRightCount,
            HousingLedRightStart = panel.HousingLedRightStart,
            HousingLedRightReverse = panel.HousingLedRightReverse,
            Name = panel.Name,
            IsEnabled = panel.IsEnabled,
            OnlyShowInCar = panel.OnlyShowInCar,
            SourceType = panel.SourceType,
            SystemShowFrameTiming = panel.SystemShowFrameTiming,
            WindowHandle = panel.WindowHandle.ToInt64(),
            WindowTitle = panel.WindowTitle,
            Url = panel.Url,
            PositionX = panel.PositionX,
            PositionY = panel.PositionY,
            PositionZ = panel.PositionZ,
            PitchDeg = panel.PitchDeg,
            YawDeg = panel.YawDeg,
            RollDeg = panel.RollDeg,
            WidthMeters = panel.WidthMeters,
            HeightMeters = panel.HeightMeters,
            HeadLocked = panel.HeadLocked,
            OpaqueBackground = panel.OpaqueBackground,
            IsLocked = panel.IsLocked
        };

        public OverlayPanel ToPanel()
        {
            var panel = new OverlayPanel
            {
                Name = Name,
                IsEnabled = IsEnabled,
                OnlyShowInCar = OnlyShowInCar,
                SourceType = SourceType,
                SystemShowFrameTiming = SystemShowFrameTiming,
                WindowHandle = new IntPtr(WindowHandle),
                WindowTitle = WindowTitle,
                Url = Url,
                PositionX = PositionX,
                PositionY = PositionY,
                PositionZ = PositionZ,
                PitchDeg = PitchDeg,
                YawDeg = YawDeg,
                RollDeg = RollDeg,
                WidthMeters = WidthMeters,
                HeightMeters = HeightMeters,
                HeadLocked = HeadLocked,
                OpaqueBackground = OpaqueBackground,
                IsLocked = IsLocked,
                ImagePath = ImagePath ?? string.Empty,
                VisorColor = VisorColor ?? "#1A1A26",
                VisorOpacity = VisorOpacity,
                VisorEndColor = VisorEndColor ?? "#1A1A26",
                VisorEndOpacity = VisorEndOpacity,
                VisorCoverage = VisorCoverage,
                VisorCurve = VisorCurve,
                VisorScratches = VisorScratches,
                VisorDirt = VisorDirt,
                VisorBubbles = VisorBubbles,
                VisorSeed = VisorSeed,
                VisorOffsetX = VisorOffsetX,
                VisorOffsetY = VisorOffsetY,
                VisorOffsetZ = VisorOffsetZ,
                VisorSize = VisorSize > 0 ? VisorSize : 1f,
                VisorText = VisorText ?? string.Empty,
                VisorTextColor = VisorTextColor ?? "#FFFFFF",
                VisorTextOpacity = VisorTextOpacity,
                VisorTextSize = VisorTextSize,
                VisorTextBlur = VisorTextBlur,
                VisorOpenAngle = VisorOpenAngle,
                VisorEdgeCurve = VisorEdgeCurve,
                VisorTextFont = VisorTextFont ?? "Arial",
                VisorTextBold = VisorTextBold,
                VisorTextItalic = VisorTextItalic,
                HousingEnabled = HousingEnabled,
                HousingBezelWidthMm = HousingBezelWidthMm > 0 ? HousingBezelWidthMm : 12f,
                HousingBezelTopMm = ValidBezel(HousingBezelTopMm, HousingBezelWidthMm),
                HousingBezelBottomMm = ValidBezel(HousingBezelBottomMm, HousingBezelWidthMm),
                HousingBezelLeftMm = ValidBezel(HousingBezelLeftMm, HousingBezelWidthMm),
                HousingBezelRightMm = ValidBezel(HousingBezelRightMm, HousingBezelWidthMm),
                HousingLogoPath = HousingLogoPath ?? string.Empty,
                HousingLogoPosition = Enum.IsDefined(HousingLogoPosition)
                    ? HousingLogoPosition : global::Donutz_VR_HUD.Models.HousingLogoPosition.None,
                HousingLogoWidthMm = float.IsFinite(HousingLogoWidthMm) ? Math.Clamp(HousingLogoWidthMm, 5f, 100f) : 40f,
                HousingDepthMm = HousingDepthMm > 0 ? HousingDepthMm : 25f,
                HousingDisplayRecessMm = HousingDisplayRecessMm,
                HousingColor = HousingColor ?? "#202022",
                HousingRoughness = HousingRoughness,
                HousingMetallic = HousingMetallic,
                HousingCornerRadiusMm = HousingCornerRadiusMm >= 0 ? HousingCornerRadiusMm : 4f,
                HousingRenderMode = HousingRenderMode switch
                {
                    global::Donutz_VR_HUD.Models.HousingRenderMode.Quads => global::Donutz_VR_HUD.Models.HousingRenderMode.Mesh,
                    global::Donutz_VR_HUD.Models.HousingRenderMode.HeadFacingStereo => global::Donutz_VR_HUD.Models.HousingRenderMode.DisplayPlaneStereo,
                    global::Donutz_VR_HUD.Models.HousingRenderMode.Projection => global::Donutz_VR_HUD.Models.HousingRenderMode.DisplayPlaneStereo,
                    global::Donutz_VR_HUD.Models.HousingRenderMode.Experimental => global::Donutz_VR_HUD.Models.HousingRenderMode.DisplayPlaneStereo,
                    _ => HousingRenderMode
                },
                HousingRenderScale = HousingRenderScale > 0 ? HousingRenderScale : 1f,
                HousingMotionEnabled = HousingMotionEnabled,
                HousingMotionStrength = float.IsFinite(HousingMotionStrength) ? Math.Clamp(HousingMotionStrength, 0f, 1f) : 0.35f,
                HousingProfileName = HousingProfileName ?? HousingProfile.DefaultName,
                HousingLedsEnabled = HousingLedsEnabled,
                HousingLedShape = Enum.IsDefined(HousingLedShape) ? HousingLedShape : global::Donutz_VR_HUD.Models.HousingLedShape.Round,
                HousingLedSize = HousingLedSize,
                HousingLedCount = HousingLedCount,
                HousingLedStart = HousingLedStart,
                HousingLedBrightness = HousingLedBrightness,
                HousingLedWidth = HousingLedWidth,
                HousingLedReverse = HousingLedReverse,
                HousingLedTopEnabled = HousingLedTopEnabled,
                HousingLedBottomEnabled = HousingLedBottomEnabled,
                HousingLedBottomCount = Math.Clamp(HousingLedBottomCount, 1, 64),
                HousingLedBottomStart = Math.Clamp(HousingLedBottomStart, 1, 256),
                HousingLedBottomReverse = HousingLedBottomReverse,
                HousingLedLeftEnabled = HousingLedLeftEnabled,
                HousingLedLeftCount = Math.Clamp(HousingLedLeftCount, 1, 64),
                HousingLedLeftStart = Math.Clamp(HousingLedLeftStart, 1, 256),
                HousingLedLeftReverse = HousingLedLeftReverse,
                HousingLedRightEnabled = HousingLedRightEnabled,
                HousingLedRightCount = Math.Clamp(HousingLedRightCount, 1, 64),
                HousingLedRightStart = Math.Clamp(HousingLedRightStart, 1, 256),
                HousingLedRightReverse = HousingLedRightReverse
            };

            return panel;
        }

        private static float ValidBezel(float? value, float legacyValue) =>
            value.HasValue && float.IsFinite(value.Value)
                ? Math.Clamp(value.Value, 0f, 100f)
                : Math.Clamp(legacyValue > 0 && float.IsFinite(legacyValue) ? legacyValue : 12f, 0f, 100f);
    }

    /// <summary>Serializable snapshot of the "VR Reset" button binding.</summary>
    public sealed class ResetBindingSettings
    {
        public Guid DeviceInstanceGuid { get; set; }
        public string DeviceName { get; set; } = string.Empty;
        public int ButtonIndex { get; set; } = -1;
    }

    /// <summary>Serializable snapshot of a single panel-nudge action binding.</summary>
    public sealed class NudgeBindingSettings
    {
        public Guid DeviceInstanceGuid { get; set; }
        public string DeviceName { get; set; } = string.Empty;
        public int ButtonIndex { get; set; } = -1;
    }

    /// <summary>Top-level application settings persisted between sessions.</summary>
    public sealed class AppSettings
    {
        public List<PanelSettings> Panels { get; set; } = new();

        /// <summary>Legacy single-binding slot, kept only for reading old settings files. Use <see cref="ResetBindings"/> instead.</summary>
        public ResetBindingSettings? ResetBinding { get; set; }

        /// <summary>All "VR Reset" button bindings (multiple wheel/controller buttons can trigger a recenter).</summary>
        public List<ResetBindingSettings> ResetBindings { get; set; } = new();

        /// <summary>Wheel/button box buttons that open/close (toggle) the helmet visor.</summary>
        public List<ResetBindingSettings> VisorToggleBindings { get; set; } = new();

        /// <summary>Bindings for controller-driven panel fine-tuning ("nudge"), keyed by <see cref="Models.PanelSourceType"/>-agnostic action name.</summary>
        public Dictionary<string, NudgeBindingSettings> NudgeBindings { get; set; } = new();

        /// <summary>
        /// If true, the app automatically loads the best-matching saved
        /// profile based on the currently running simulation process and
        /// (if available via SimHub) the active car.
        /// </summary>
        public bool AutoLoadProfiles { get; set; }

        /// <summary>
        /// If true, the app automatically saves the current panel
        /// configuration for the detected game and car when changing cars
        /// or when the simulation is detected as no longer running, so manual
        /// updating is not required.
        /// </summary>
        public bool AutoSaveProfileOnSimExit { get; set; }

        /// <summary>
        /// If true, closing the main window (X button) minimizes the app to
        /// the system tray instead of exiting the process. The app can then
        /// be restored via the tray icon or fully exited via its context menu.
        /// </summary>
        public bool CloseToTray { get; set; }

        /// <summary>Optional manually selected SimHub installation folder.</summary>
        public string? SimHubDirectory { get; set; }

        public bool SpotterEnabled { get; set; }
        public string SpotterColor { get; set; } = "#808080";
        public double SpotterOpacity { get; set; } = 0.35;
        public double SpotterWidth { get; set; } = 0.55;
        public bool SpotterFlickerEnabled { get; set; } = true;
        public double SpotterFlickerStrength { get; set; } = 1.0;
        public bool SpotterFlickerFullRange { get; set; }
        public double SpotterFlickerSpeed { get; set; } = 0.8;

        /// <summary>
        /// Legacy UI language setting ("de" or "en") kept only for backward
        /// compatibility with older settings files. The app is English-only
        /// now, so this value is no longer read or written.
        /// </summary>
        public string Language { get; set; } = "en";
    }
}
