using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Donutz_VR_HUD.Models
{
    public enum PanelSourceType
    {
        WindowCapture,
        WebDashboard,
        TestPattern,
        Image,
        Visor,
        System
    }

    /// <summary>
    /// Configuration for a single overlay panel: what it shows (a captured
    /// window or a web dashboard URL) and where/how it is placed in 3D space
    /// relative to the player (position, rotation, size).
    /// </summary>
    public sealed class OverlayPanel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (Equals(field, value))
            {
                return false;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            return true;
        }

        public Guid Id { get; } = Guid.NewGuid();

        private bool _isFixed;
        public bool IsFixed
        {
            get => _isFixed;
            set => Set(ref _isFixed, value);
        }

        private string _name = "Panel";
        public string Name { get => _name; set => Set(ref _name, value); }

        private bool _isEnabled = true;
        public bool IsEnabled { get => _isEnabled; set => Set(ref _isEnabled, value); }

        private bool _onlyShowInCar;
        public bool OnlyShowInCar { get => _onlyShowInCar; set => Set(ref _onlyShowInCar, value); }

        private PanelSourceType _sourceType = PanelSourceType.WebDashboard;
        public PanelSourceType SourceType { get => _sourceType; set => Set(ref _sourceType, value); }

        private bool _systemShowFrameTiming;
        public bool SystemShowFrameTiming { get => _systemShowFrameTiming; set => Set(ref _systemShowFrameTiming, value); }

        /// <summary>Handle of the desktop window to capture (SourceType == WindowCapture).</summary>
        private IntPtr _windowHandle;
        public IntPtr WindowHandle { get => _windowHandle; set => Set(ref _windowHandle, value); }

        /// <summary>Human readable window title, shown in the UI once selected.</summary>
        private string _windowTitle = string.Empty;
        public string WindowTitle { get => _windowTitle; set => Set(ref _windowTitle, value); }

        /// <summary>URL to render (SourceType == WebDashboard).</summary>
        private string _url = "http://localhost:8888/simhubdash";
        public string Url { get => _url; set => Set(ref _url, value); }

        /// <summary>Path to an image file (PNG, JPG, BMP, ...) to display (SourceType == Image).</summary>
        private string _imagePath = string.Empty;
        public string ImagePath { get => _imagePath; set => Set(ref _imagePath, value); }

        /// <summary>Sun strip color ("#RRGGBB") at the top of the visor (SourceType == Visor).</summary>
        private string _visorColor = "#000000";
        public string VisorColor { get => _visorColor; set => Set(ref _visorColor, value); }

        /// <summary>Sun strip strength (0..1).</summary>
        private float _visorOpacity = 0.68f;
        public float VisorOpacity { get => _visorOpacity; set => Set(ref _visorOpacity, value); }

        /// <summary>Glass tint color ("#RRGGBB") of the whole visor.</summary>
        private string _visorEndColor = "#1A1A26";
        public string VisorEndColor { get => _visorEndColor; set => Set(ref _visorEndColor, value); }

        /// <summary>Glass tint strength (0..1) of the whole visor. Defaults to 0 (clear).</summary>
        private float _visorEndOpacity = 0.2f;
        public float VisorEndOpacity { get => _visorEndOpacity; set => Set(ref _visorEndOpacity, value); }

        /// <summary>How far (0..1) the sun strip reaches down from the top of the visor.</summary>
        private float _visorCoverage = 0.58f;
        public float VisorCoverage { get => _visorCoverage; set => Set(ref _visorCoverage, value); }

        /// <summary>How strongly (0..1) the sun strip's lower edge dips toward the middle.</summary>
        private float _visorCurve = 0f;
        public float VisorCurve { get => _visorCurve; set => Set(ref _visorCurve, value); }

        /// <summary>Amount (0..1) of fine scratches on the visor that catch the light as the head moves.</summary>
        private float _visorScratches = 0.03f;
        public float VisorScratches { get => _visorScratches; set => Set(ref _visorScratches, value); }

        /// <summary>Amount (0..1) of out-of-focus dirt/dust specks on the visor.</summary>
        private float _visorDirt = 0f;
        public float VisorDirt { get => _visorDirt; set => Set(ref _visorDirt, value); }

        /// <summary>Amount (0..1) of small air bubbles trapped in the visor material.</summary>
        private float _visorBubbles = 0.05f;
        public float VisorBubbles { get => _visorBubbles; set => Set(ref _visorBubbles, value); }

        /// <summary>Random seed for the scratch/dirt/bubble layout, so each visor can look different.</summary>
        private int _visorSeed = 1;
        public int VisorSeed { get => _visorSeed; set => Set(ref _visorSeed, value); }

        /// <summary>Visor shell center offset from the head in meters (x right, y up, z back).</summary>
        private float _visorOffsetX;
        public float VisorOffsetX { get => _visorOffsetX; set => Set(ref _visorOffsetX, value); }

        private float _visorOffsetY = -0.10f;
        public float VisorOffsetY { get => _visorOffsetY; set => Set(ref _visorOffsetY, value); }

        private float _visorOffsetZ = 0.24f;
        public float VisorOffsetZ { get => _visorOffsetZ; set => Set(ref _visorOffsetZ, value); }

        /// <summary>Visor shell size multiplier (1 = default helmet size).</summary>
        private float _visorSize = 2.85f;
        public float VisorSize { get => _visorSize; set => Set(ref _visorSize, value); }

        /// <summary>Lettering on the sun strip (e.g. car brand), shown mirrored and out of focus.</summary>
        private string _visorText = "DONUTZ";
        public string VisorText { get => _visorText; set => Set(ref _visorText, value ?? string.Empty); }

        private string _visorTextColor = "#FFFFFF";
        public string VisorTextColor { get => _visorTextColor; set => Set(ref _visorTextColor, value); }

        private float _visorTextOpacity = 0.09f;
        public float VisorTextOpacity { get => _visorTextOpacity; set => Set(ref _visorTextOpacity, value); }

        private float _visorTextSize = 1f;
        public float VisorTextSize { get => _visorTextSize; set => Set(ref _visorTextSize, value); }

        private float _visorTextBlur = 0.32f;
        public float VisorTextBlur { get => _visorTextBlur; set => Set(ref _visorTextBlur, value); }

        private float _visorOpenAngle = 59f;
        public float VisorOpenAngle { get => _visorOpenAngle; set => Set(ref _visorOpenAngle, value); }

        private float _visorEdgeCurve = 0.18f;
        public float VisorEdgeCurve { get => _visorEdgeCurve; set => Set(ref _visorEdgeCurve, value); }

        private string _visorTextFont = "Bahnschrift";
        public string VisorTextFont { get => _visorTextFont; set => Set(ref _visorTextFont, string.IsNullOrWhiteSpace(value) ? "Arial" : value); }

        /// <summary>If true, a procedural 3D housing (bezel + back shell) is drawn around the panel.</summary>
        private bool _housingEnabled;
        public bool HousingEnabled { get => _housingEnabled; set => Set(ref _housingEnabled, value); }

        /// <summary>Legacy uniform bezel width retained for older saved profiles.</summary>
        private float _housingBezelWidthMm = 12f;
        public float HousingBezelWidthMm { get => _housingBezelWidthMm; set => Set(ref _housingBezelWidthMm, value); }

        private float _housingBezelTopMm = 12f;
        public float HousingBezelTopMm { get => _housingBezelTopMm; set => Set(ref _housingBezelTopMm, float.IsFinite(value) ? Math.Clamp(value, 0f, 100f) : 12f); }

        private float _housingBezelBottomMm = 12f;
        public float HousingBezelBottomMm { get => _housingBezelBottomMm; set => Set(ref _housingBezelBottomMm, float.IsFinite(value) ? Math.Clamp(value, 0f, 100f) : 12f); }

        private float _housingBezelLeftMm = 12f;
        public float HousingBezelLeftMm { get => _housingBezelLeftMm; set => Set(ref _housingBezelLeftMm, float.IsFinite(value) ? Math.Clamp(value, 0f, 100f) : 12f); }

        private float _housingBezelRightMm = 12f;
        public float HousingBezelRightMm { get => _housingBezelRightMm; set => Set(ref _housingBezelRightMm, float.IsFinite(value) ? Math.Clamp(value, 0f, 100f) : 12f); }

        private string _housingLogoPath = string.Empty;
        public string HousingLogoPath { get => _housingLogoPath; set => Set(ref _housingLogoPath, value ?? string.Empty); }

        private HousingLogoPosition _housingLogoPosition;
        public HousingLogoPosition HousingLogoPosition { get => _housingLogoPosition; set => Set(ref _housingLogoPosition, value); }

        private float _housingLogoWidthMm = 40f;
        public float HousingLogoWidthMm { get => _housingLogoWidthMm; set => Set(ref _housingLogoWidthMm, float.IsFinite(value) ? Math.Clamp(value, 5f, 100f) : 40f); }

        /// <summary>Housing depth (front to back) in millimeters.</summary>
        private float _housingDepthMm = 25f;
        public float HousingDepthMm { get => _housingDepthMm; set => Set(ref _housingDepthMm, value); }

        /// <summary>Distance from the bezel's front to the display surface, in millimeters.</summary>
        private float _housingDisplayRecessMm = 3f;
        public float HousingDisplayRecessMm { get => _housingDisplayRecessMm; set => Set(ref _housingDisplayRecessMm, float.IsFinite(value) ? Math.Clamp(value, 0f, 20f) : 3f); }

        /// <summary>Housing base color ("#RRGGBB").</summary>
        private string _housingColor = "#202022";
        public string HousingColor { get => _housingColor; set => Set(ref _housingColor, value); }

        /// <summary>Surface roughness (0 = glossy, 1 = matte).</summary>
        private float _housingRoughness = 0.6f;
        public float HousingRoughness { get => _housingRoughness; set => Set(ref _housingRoughness, value); }

        /// <summary>Metallic factor (0 = plastic, 1 = metal).</summary>
        private float _housingMetallic;
        public float HousingMetallic { get => _housingMetallic; set => Set(ref _housingMetallic, value); }

        /// <summary>Outer corner radius of the housing in millimeters.</summary>
        private float _housingCornerRadiusMm = 4f;
        public float HousingCornerRadiusMm { get => _housingCornerRadiusMm; set => Set(ref _housingCornerRadiusMm, value); }

        /// <summary>Display-plane stereo housing is the default.</summary>
        private HousingRenderMode _housingRenderMode = HousingRenderMode.DisplayPlaneStereo;
        public HousingRenderMode HousingRenderMode { get => _housingRenderMode; set => Set(ref _housingRenderMode, value); }

        /// <summary>Resolution scale of the 3D mesh housing layer (0.5..1.0).</summary>
        private float _housingRenderScale = 1f;
        public float HousingRenderScale { get => _housingRenderScale; set => Set(ref _housingRenderScale, Math.Clamp(value, 0.5f, 1f)); }

        private bool _housingMotionEnabled;
        public bool HousingMotionEnabled { get => _housingMotionEnabled; set => Set(ref _housingMotionEnabled, value); }

        private float _housingMotionStrength = 0.35f;
        public float HousingMotionStrength
        {
            get => _housingMotionStrength;
            set => Set(ref _housingMotionStrength, float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0.35f);
        }

        /// <summary>Name of the housing profile (see <see cref="HousingProfile"/>) used in mesh mode.</summary>
        private string _housingProfileName = HousingProfile.DefaultName;
        public string HousingProfileName { get => _housingProfileName; set => Set(ref _housingProfileName, string.IsNullOrWhiteSpace(value) ? HousingProfile.DefaultName : value); }

        private bool _housingLedsEnabled;
        public bool HousingLedsEnabled { get => _housingLedsEnabled; set => Set(ref _housingLedsEnabled, value); }

        private HousingLedShape _housingLedShape = HousingLedShape.Round;
        public HousingLedShape HousingLedShape { get => _housingLedShape; set => Set(ref _housingLedShape, value); }

        private float _housingLedSize = 1f;
        public float HousingLedSize { get => _housingLedSize; set => Set(ref _housingLedSize, float.IsFinite(value) ? Math.Clamp(value, 0.25f, 2f) : 1f); }

        private int _housingLedCount = 16;
        public int HousingLedCount { get => _housingLedCount; set => Set(ref _housingLedCount, Math.Clamp(value, 1, 64)); }

        private int _housingLedStart = 1;
        public int HousingLedStart { get => _housingLedStart; set => Set(ref _housingLedStart, Math.Clamp(value, 1, 256)); }

        private float _housingLedBrightness = 0.6f;
        public float HousingLedBrightness { get => _housingLedBrightness; set => Set(ref _housingLedBrightness, float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0.6f); }

        private float _housingLedWidth = 0.8f;
        public float HousingLedWidth { get => _housingLedWidth; set => Set(ref _housingLedWidth, float.IsFinite(value) ? Math.Clamp(value, 0.1f, 1f) : 0.8f); }

        private bool _housingLedReverse;
        public bool HousingLedReverse { get => _housingLedReverse; set => Set(ref _housingLedReverse, value); }

        // HousingLedCount/Start/Reverse describe the top edge; the other edges are optional.
        private bool _housingLedTopEnabled = true;
        public bool HousingLedTopEnabled { get => _housingLedTopEnabled; set => Set(ref _housingLedTopEnabled, value); }

        private bool _housingLedBottomEnabled;
        public bool HousingLedBottomEnabled { get => _housingLedBottomEnabled; set => Set(ref _housingLedBottomEnabled, value); }
        private int _housingLedBottomCount = 16;
        public int HousingLedBottomCount { get => _housingLedBottomCount; set => Set(ref _housingLedBottomCount, Math.Clamp(value, 1, 64)); }
        private int _housingLedBottomStart = 17;
        public int HousingLedBottomStart { get => _housingLedBottomStart; set => Set(ref _housingLedBottomStart, Math.Clamp(value, 1, 256)); }
        private bool _housingLedBottomReverse;
        public bool HousingLedBottomReverse { get => _housingLedBottomReverse; set => Set(ref _housingLedBottomReverse, value); }

        private bool _housingLedLeftEnabled;
        public bool HousingLedLeftEnabled { get => _housingLedLeftEnabled; set => Set(ref _housingLedLeftEnabled, value); }
        private int _housingLedLeftCount = 8;
        public int HousingLedLeftCount { get => _housingLedLeftCount; set => Set(ref _housingLedLeftCount, Math.Clamp(value, 1, 64)); }
        private int _housingLedLeftStart = 33;
        public int HousingLedLeftStart { get => _housingLedLeftStart; set => Set(ref _housingLedLeftStart, Math.Clamp(value, 1, 256)); }
        private bool _housingLedLeftReverse;
        public bool HousingLedLeftReverse { get => _housingLedLeftReverse; set => Set(ref _housingLedLeftReverse, value); }

        private bool _housingLedRightEnabled;
        public bool HousingLedRightEnabled { get => _housingLedRightEnabled; set => Set(ref _housingLedRightEnabled, value); }
        private int _housingLedRightCount = 8;
        public int HousingLedRightCount { get => _housingLedRightCount; set => Set(ref _housingLedRightCount, Math.Clamp(value, 1, 64)); }
        private int _housingLedRightStart = 41;
        public int HousingLedRightStart { get => _housingLedRightStart; set => Set(ref _housingLedRightStart, Math.Clamp(value, 1, 256)); }
        private bool _housingLedRightReverse;
        public bool HousingLedRightReverse { get => _housingLedRightReverse; set => Set(ref _housingLedRightReverse, value); }

        private bool _visorTextBold = true;
        public bool VisorTextBold { get => _visorTextBold; set => Set(ref _visorTextBold, value); }

        private bool _visorTextItalic = true;
        public bool VisorTextItalic { get => _visorTextItalic; set => Set(ref _visorTextItalic, value); }

        // Position in meters, relative to the player (OpenXR local space).
        private float _positionX;
        public float PositionX { get => _positionX; set => Set(ref _positionX, value); }

        private float _positionY;
        public float PositionY { get => _positionY; set => Set(ref _positionY, value); }

        private float _positionZ = -1.0f;
        public float PositionZ { get => _positionZ; set => Set(ref _positionZ, value); }

        // Rotation in degrees.
        private float _pitchDeg;
        public float PitchDeg { get => _pitchDeg; set => Set(ref _pitchDeg, value); }

        private float _yawDeg;
        public float YawDeg { get => _yawDeg; set => Set(ref _yawDeg, value); }

        private float _rollDeg;
        public float RollDeg { get => _rollDeg; set => Set(ref _rollDeg, value); }

        /// <summary>
        /// If true, the panel follows the headset like a head-locked HUD
        /// (the pre-cockpit-anchor behavior). If false (default), the panel
        /// stays fixed in the world relative to the driver's seated
        /// position/orientation, like a real cockpit dashboard element.
        /// </summary>
        private bool _headLocked;
        public bool HeadLocked { get => _headLocked; set => Set(ref _headLocked, value); }

        /// <summary>
        /// If true, the panel's quad is composited fully opaque (its
        /// texture's alpha channel is ignored), so transparent areas of the
        /// source (e.g. a dashboard with a transparent background) show up
        /// as solid black instead of letting the scene behind the panel show
        /// through. If false (default), alpha-blending is used.
        /// </summary>
        private bool _opaqueBackground;
        public bool OpaqueBackground { get => _opaqueBackground; set => Set(ref _opaqueBackground, value); }

        /// <summary>
        /// If true, this panel's position/rotation/scale controls are
        /// disabled in the UI to prevent accidentally moving the wrong
        /// panel. The panel keeps rendering normally; only editing is
        /// blocked.
        /// </summary>
        private bool _isLocked;
        public bool IsLocked { get => _isLocked; set => Set(ref _isLocked, value); }

        // Size in meters.
        private float _widthMeters = 0.4f;
        public float WidthMeters
        {
            get => _widthMeters;
            set
            {
                if (Set(ref _widthMeters, value))
                {
                    OnPropertyChanged(nameof(Scale));
                }
            }
        }

        private float _heightMeters = 0.3f;
        public float HeightMeters
        {
            get => _heightMeters;
            set
            {
                if (Set(ref _heightMeters, value))
                {
                    OnPropertyChanged(nameof(Scale));
                }
            }
        }

        /// <summary>
        /// Aspect ratio (width / height) captured the first time the panel's
        /// size is set, used so that <see cref="Scale"/> can resize the
        /// panel uniformly without distorting it.
        /// </summary>
        private float? _aspectRatio;

        /// <summary>
        /// Single-slider size control: setting this scales both
        /// <see cref="WidthMeters"/> and <see cref="HeightMeters"/>
        /// proportionally, preserving the panel's aspect ratio.
        /// </summary>
        public float Scale
        {
            get => _heightMeters;
            set
            {
                if (value <= 0)
                {
                    return;
                }

                _aspectRatio ??= _heightMeters > 0 ? _widthMeters / _heightMeters : 4f / 3f;

                var newHeight = value;
                var newWidth = newHeight * _aspectRatio.Value;

                var changed = false;
                if (!Equals(_widthMeters, newWidth))
                {
                    _widthMeters = newWidth;
                    changed = true;
                }
                if (!Equals(_heightMeters, newHeight))
                {
                    _heightMeters = newHeight;
                    changed = true;
                }

                if (changed)
                {
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WidthMeters)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeightMeters)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Scale)));
                }
            }
        }

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
