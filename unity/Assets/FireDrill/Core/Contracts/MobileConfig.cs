namespace FireDrill.Core
{
    /// <summary>mobile_lens.json (SPEC_MOBILE 5.1, 6.2): left/right lens composite on the phone screen, radial
    /// pre-distortion and the case mount offset. A field-tuned copy may be saved to persistentDataPath and wins.</summary>
    public sealed class MobileLensConfig
    {
        public int SchemaVersion { get; set; }
        public float ScreenDpi { get; set; }
        public int RenderWidthPx { get; set; }
        public float ImageWidthMm { get; set; }
        public float Scale { get; set; }
        public float LensSeparationMm { get; set; }
        public float HorizontalOffsetMm { get; set; }
        public float VerticalOffsetMm { get; set; }
        public float DistortionRadiusMm { get; set; }
        public float K1 { get; set; }
        public float K2 { get; set; }
        public bool UiPremultiplied { get; set; }
        public float MountOffsetM { get; set; }
        public int DisplayLayer { get; set; }
        public CalibrationSettings Calibration { get; set; }

        public sealed class CalibrationSettings
        {
            public bool OnStart { get; set; }
            public float LongPressS { get; set; }
            public int GridLines { get; set; }
            public float GridAlpha { get; set; }
            public CalibrationSteps Steps { get; set; }
        }

        public sealed class CalibrationSteps
        {
            public float Scale { get; set; }
            public float LensSeparationMm { get; set; }
            public float HorizontalOffsetMm { get; set; }
            public float VerticalOffsetMm { get; set; }
            public float K1 { get; set; }
            public float K2 { get; set; }
        }

        public MobileLensConfig Clone() =>
            FireDrillJson.Deserialize<MobileLensConfig>(FireDrillJson.Serialize(this));
    }

    /// <summary>mobile_input.json (SPEC_MOBILE 5.3, 6, 9.2): handle check radius and hold, gaze dwell, volume-key abort.
    /// Platform input numbers only; evaluation.json and the golden logs are unaffected.</summary>
    public sealed class MobileInputConfig
    {
        public int SchemaVersion { get; set; }
        public float HandleCheckRadiusM { get; set; }
        public float HandleHoldS { get; set; }
        public float GazeDwellS { get; set; }
        public float AbortHoldS { get; set; }
        public string AbortBy { get; set; }
        public bool CaptureVolumeKeys { get; set; }
        public float ObservationMaxGapS { get; set; }
        public float HandMaxAgeS { get; set; }
        public float HandUiDistanceM { get; set; }
        public HandInteractionSettings HandInteraction { get; set; }
        public ChoiceUi ChoiceUi { get; set; }
    }

    /// <summary>Worn hand gestures (SPEC_MOBILE 6, 6.4). Input numbers only, like the handle check.</summary>
    public sealed class HandInteractionSettings
    {
        public float GrabCurlRatio { get; set; }
        public float ReleaseCurlRatio { get; set; }
        public int MinCurledFingers { get; set; }
        public float GrabRadiusM { get; set; }
        public float NearFaceSpan { get; set; }
        public float TowelHoldS { get; set; }
    }

    public sealed class ChoiceUi
    {
        public float GazeDotPx { get; set; }
        public float FillHeightPx { get; set; }
        public string FillColor { get; set; }
    }
}
