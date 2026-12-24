using System.Runtime.InteropServices;

namespace Donutz_VR_HUD.Shared
{
    /// <summary>
    /// Shared message layout for the named-pipe IPC between the WPF
    /// configuration app (client) and the native OpenXR API layer
    /// (<c>NativeLayer/IpcServer.cpp</c>, server, hosted inside the target
    /// VR application's process, e.g. iRacing.exe).
    ///
    /// This mirrors the OpenKneeboard-style architecture: the layer owns the
    /// real OpenXR session/frame loop of the host application and simply
    /// receives panel transform + frame updates from this app to compose as
    /// additional XrCompositionLayerQuad entries in xrEndFrame.
    ///
    /// Wire format: [MessageType:byte][PayloadLength:int32][Payload bytes].
    /// Multi-byte fields are little-endian (native x64).
    /// </summary>
    public enum OverlayIpcMessageType : byte
    {
        /// <summary>Client -> server: create/update a panel's transform and visibility.</summary>
        SetPanelTransform = 1,

        /// <summary>Client -> server: a new frame's D3D11 shared texture handle is available for a panel.</summary>
        UpdateFrame = 2,

        /// <summary>Client -> server: remove a panel entirely.</summary>
        RemovePanel = 3,

        /// <summary>Client -> server: recenter all panels relative to the current head pose.</summary>
        Recenter = 4,

        /// <summary>
        /// Client -> server: tells the native layer whether the app's edit
        /// mode is currently active. VR controller input (grabbing/nudging
        /// panels) is only processed by NativeLayer/ControllerInput.cpp
        /// while this is true, so the controllers stay inert unless the
        /// user has explicitly enabled Edit Mode in the GUI.
        /// </summary>
        SetEditModeActive = 5,

        /// <summary>
        /// Client -> server: marks a panel as the procedural helmet visor and
        /// sets its look. The native layer renders it per eye as a 3D shell
        /// (see NativeLayer/VisorRenderer.cpp) instead of a textured quad.
        /// </summary>
        SetVisorParams = 6,

        /// <summary>
        /// Client -> server: enables/configures the optional procedural 3D
        /// housing (bezel + back shell) drawn around a panel's quad. See
        /// NativeLayer/HousingRenderer.cpp.
        /// </summary>
        SetHousingParams = 7,

        /// <summary>
        /// Client -> server: housing cross-section profile (variable length,
        /// see <see cref="SetHousingProfileHeader"/>).
        /// </summary>
        SetHousingProfile = 8,

        /// <summary>Client -> server: per-panel RPM strip layout.</summary>
        SetHousingLeds = 9,

        /// <summary>Client -> server: uint16 color count followed by RGB bytes (up to 256 LEDs).</summary>
        UpdateLedColors = 10,

        /// <summary>Client -> server: current vertical acceleration (heave) in G.</summary>
        SetMotionTelemetry = 11,

        /// <summary>Client -> server: panel GUID heartbeat; hide this transient panel after one second without a heartbeat.</summary>
        TransientPanelHeartbeat = 12,

        /// <summary>Client -> server: request latest frame timing snapshot.</summary>
        RequestFrameTiming = 13,

        /// <summary>Client -> server: request measured CPU/GPU timings and runtime frame period.</summary>
        RequestPerformance = 14,

        /// <summary>
        /// Server -> client: a VR controller grab ended, reporting the
        /// panel's final position/rotation so the app can update its
        /// <c>OverlayPanel</c> model and persist it. See
        /// NativeLayer/ControllerInput.cpp.
        /// </summary>
        PanelTransformUpdated = 100,

        /// <summary>
        /// Server -> client: a VR controller thumbstick nudge was detected;
        /// the payload's value mirrors
        /// <see cref="Donutz_VR_HUD.Input.NudgeAction"/>'s ordering. See
        /// NativeLayer/ControllerInput.cpp.
        /// </summary>
        ControllerNudgeAction = 101,

        /// <summary>
        /// Server -> client: a VR controller just grabbed a panel (trigger
        /// pressed while pointing at it). Used by the app to auto-activate
        /// edit mode. See NativeLayer/ControllerInput.cpp.
        /// </summary>
        ControllerGrabStarted = 102,

        /// <summary>Server -> client: two float32 values, submission interval and HUD layer elapsed time in milliseconds; zero interval means unavailable.</summary>
        FrameTiming = 103,

        /// <summary>Server -> client: CPU, GPU and predicted frame period in ms; negative timings are unavailable.</summary>
        Performance = 104,
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SetPanelTransformMessage
    {
        public Guid PanelId;
        [MarshalAs(UnmanagedType.I1)] public bool Enabled;
        public float PositionX, PositionY, PositionZ;
        public float RotationDegX, RotationDegY, RotationDegZ;
        public float WidthMeters;
        public float HeightMeters;

        /// <summary>
        /// If true, the panel follows the headset (VIEW space) instead of
        /// staying fixed relative to the driver's cockpit-anchored position
        /// (LOCAL space, the default).
        /// </summary>
        [MarshalAs(UnmanagedType.I1)] public bool HeadLocked;

        /// <summary>
        /// If true, the panel's quad is composited fully opaque (alpha
        /// channel ignored), so transparent source pixels show up as solid
        /// black instead of letting the scene behind the panel show through.
        /// </summary>
        [MarshalAs(UnmanagedType.I1)] public bool OpaqueBackground;

        /// <summary>
        /// If true, the panel is a helper visual (e.g. the edit-mode HUD or
        /// highlight frame) and is ignored by the VR controller laser
        /// hit-test, so it can't be hovered/grabbed instead of a real panel.
        /// </summary>
        [MarshalAs(UnmanagedType.I1)] public bool NonInteractive;
    }

    /// <summary>
    /// Maximum number of UTF-16 characters (including the terminating null)
    /// that fit in <see cref="UpdateFrameMessage.SharedHandleName"/>.
    /// </summary>
    public static class OverlayIpcContractConstants
    {
        public const int SharedHandleNameLength = 128;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
    public unsafe struct UpdateFrameMessage
    {
        public Guid PanelId;
        public int Width;
        public int Height;

        /// <summary>
        /// Name passed to IDXGIResource1::CreateSharedHandle (and read back
        /// via ID3D11Device1::OpenSharedResourceByName by the native layer).
        /// A raw NT handle value is only valid within the process that
        /// created it, so a *named* shared handle is required for this to
        /// work across process boundaries (this app -> host VR app, e.g.
        /// iRacing.exe). Null-terminated, fixed-size to keep the wire format
        /// simple.
        /// </summary>
        public fixed char SharedHandleName[OverlayIpcContractConstants.SharedHandleNameLength];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct RemovePanelMessage
    {
        public Guid PanelId;
    }

    // Recenter has no payload.

    /// <summary>Client -> server. See <see cref="OverlayIpcMessageType.SetEditModeActive"/>.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SetEditModeActiveMessage
    {
        [MarshalAs(UnmanagedType.I1)] public bool Active;
    }

    /// <summary>Client -> server. See <see cref="OverlayIpcMessageType.SetVisorParams"/>. Colors are 0..1 sRGB.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
    public struct SetVisorParamsMessage
    {
        public Guid PanelId;
        public float SunR, SunG, SunB, SunOpacity;
        public float TintR, TintG, TintB, TintOpacity;
        public float StripHeight;
        public float StripCurve;
        public float Scratches;
        public float Dirt;
        public float Bubbles;
        public uint Seed;
        public float OffsetX, OffsetY, OffsetZ;
        public float Size;
        public float TextR, TextG, TextB, TextOpacity;
        public float TextSize;
        public float TextBlur;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Text;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FontName;
        [MarshalAs(UnmanagedType.I1)] public bool Bold;
        [MarshalAs(UnmanagedType.I1)] public bool Italic;
        public float OpenAngleDeg;
        public float EdgeCurve;
    }

    /// <summary>Client -> server. See <see cref="OverlayIpcMessageType.SetHousingParams"/>. Colors are 0..1 sRGB.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
    public struct SetHousingParamsMessage
    {
        public const int LogoPathLength = 512;
        public Guid PanelId;
        [MarshalAs(UnmanagedType.I1)] public bool Enabled;

        /// <summary>Housing variant; 0 = default bezel housing. Reserved for future variants.</summary>
        public byte Style;
        public float BezelWidthMm;
        public float DepthMm;
        public float DisplayRecessMm;
        public float ColorR, ColorG, ColorB;
        public float Roughness;
        public float Metallic;
        public float CornerRadiusMm;
        public float BezelTopMm, BezelBottomMm, BezelLeftMm, BezelRightMm;
        public byte LogoPosition;
        public float LogoWidthMm;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = LogoPathLength)] public string LogoPath;

        /// <summary>0 = fallback quads, 1 = stable mesh, 2 = head-facing stereo quads, 3 = true stereo projection, 4 = display-plane stereo quads (recommended), 5 = experimental (4 plus depth check marker).</summary>
        public byte RenderMode;

        /// <summary>Housing resolution scale; mode 2 also scales the dashboard (0.5..1.0).</summary>
        public float RenderScale;
        [MarshalAs(UnmanagedType.I1)] public bool MotionEnabled;
        public float MotionStrength;
    }

    /// <summary>Client -> server. Current vertical acceleration (heave) in G.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SetMotionTelemetryMessage
    {
        public float HeaveG;
    }

    /// <summary>
    /// Client -> server. Fixed header of <see cref="OverlayIpcMessageType.SetHousingProfile"/>;
    /// followed by <see cref="PointCount"/> (InsetMm, ZMm) float pairs.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SetHousingProfileHeader
    {
        public Guid PanelId;
        public float FrontCornerRadiusMm;
        public float BackCornerRadiusMm;
        public byte CornerSegments;
        public byte PointCount;
    }

    /// <summary>One LED strip along a housing edge.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct HousingLedEdge
    {
        [MarshalAs(UnmanagedType.I1)] public bool Enabled;
        public byte Count;
        public ushort FirstIndex;
        [MarshalAs(UnmanagedType.I1)] public bool Reverse;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SetHousingLedsMessage
    {
        public Guid PanelId;
        public HousingLedEdge Top;
        public HousingLedEdge Bottom;
        public HousingLedEdge Left;
        public HousingLedEdge Right;
        public float Brightness;
        public float Width;
        public byte Shape;
        public float Size;
    }

    /// <summary>Server -> client. See <see cref="OverlayIpcMessageType.PanelTransformUpdated"/>.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct PanelTransformUpdatedMessage
    {
        public Guid PanelId;
        public float PositionX, PositionY, PositionZ;
        public float RotationDegX, RotationDegY, RotationDegZ;
    }

    /// <summary>Server -> client. See <see cref="OverlayIpcMessageType.ControllerNudgeAction"/>.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct ControllerNudgeActionMessage
    {
        public byte NudgeAction;
    }

    /// <summary>Server -> client. See <see cref="OverlayIpcMessageType.ControllerGrabStarted"/>.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct ControllerGrabStartedMessage
    {
        public Guid PanelId;
    }
}
