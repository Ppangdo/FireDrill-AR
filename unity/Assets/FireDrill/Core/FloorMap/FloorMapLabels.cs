namespace FireDrill.Core
{
    /// <summary>Korean names for the phone screens (instructor editor, start menu) and the default zone names. The JSON
    /// keeps the snake_case enum names; these are only what people read.</summary>
    public static class FloorMapLabels
    {
        public static string Of(ZoneType t) => t switch
        {
            ZoneType.Room => "방",
            ZoneType.Corridor => "복도",
            ZoneType.Stair => "계단",
            ZoneType.ElevatorLobby => "엘리베이터 홀",
            ZoneType.Exit => "출구",
            ZoneType.Refuge => "대피 공간",
            _ => t.ToString(),
        };

        public static string Of(EdgeType t) => t switch
        {
            EdgeType.Door => "문",
            EdgeType.Opening => "열린 통로",
            EdgeType.Stair => "계단",
            _ => t.ToString(),
        };

        public static string Of(ObjectKind k) => k switch
        {
            ObjectKind.Towel => "수건",
            ObjectKind.Extinguisher => "소화기",
            ObjectKind.Phone => "휴대폰",
            ObjectKind.Document => "서류",
            ObjectKind.Bag => "가방",
            ObjectKind.Alarm => "화재경보기",
            ObjectKind.Faucet => "수도꼭지",
            ObjectKind.ElevatorButton => "엘리베이터 버튼",
            ObjectKind.Window => "창문",
            _ => k.ToString(),
        };

        public static string Of(FloorCheckPoint p) => p switch
        {
            FloorCheckPoint.JambLeft => "왼쪽 문틀 바닥",
            FloorCheckPoint.JambRight => "오른쪽 문틀 바닥",
            FloorCheckPoint.TopLeft => "문틀 왼쪽 위 모서리",
            FloorCheckPoint.TopRight => "문틀 오른쪽 위 모서리",
            FloorCheckPoint.Handle => "손잡이",
            FloorCheckPoint.Pos => "위치",
            _ => p.ToString(),
        };

        public static string Of(AlignmentStatus s) => s switch
        {
            AlignmentStatus.Ok => "정상",
            AlignmentStatus.BaselineTooShort => "A-B가 너무 짧음",
            AlignmentStatus.HeightMismatch => "A와 B 바닥 높이가 다름",
            AlignmentStatus.BaselineMismatch => "등록한 A-B 거리와 다름",
            _ => s.ToString(),
        };
    }
}
