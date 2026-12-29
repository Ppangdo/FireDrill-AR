using System;
using FireDrill.Core;
using Newtonsoft.Json.Linq;

namespace FireDrill.Runtime
{
    /// <summary>A request that did not work, in words for the instructor's screen.</summary>
    public sealed class ApiFailure
    {
        /// <summary>HTTP status; 0 = the server was not reached or did not answer in time.</summary>
        public int Status { get; }
        /// <summary>error.code of the server ("map_busy", "invalid", ...), or null.</summary>
        public string Code { get; }
        public string Message { get; }
        /// <summary>409 map_busy only: who is on this map.</summary>
        public MapBusy Busy { get; }

        public ApiFailure(int status, string code, string message, MapBusy busy = null)
        {
            Status = status; Code = code; Message = message; Busy = busy;
        }

        public static ApiFailure NotReached => new ApiFailure(0, null, "서버에 닿지 않습니다. 서버 PC와 Wi-Fi를 확인하세요.");

        public static ApiFailure From(int status, string body)
        {
            if (status == 0) return NotReached;
            string code = null, message = null;
            MapBusy busy = null;
            try
            {
                var json = JObject.Parse(body ?? "");
                code = (string)json["error"]?["code"];
                message = (string)json["error"]?["message"];
                if (json["busy"] is JObject b) busy = FireDrillJson.Deserialize<MapBusy>(b.ToString());
            }
            catch (Exception e) when (e is Newtonsoft.Json.JsonException || e is ArgumentException) { } // not our server's JSON
            if (busy != null) message = $"이 층에서 다른 훈련이 진행 중입니다 (기기 {busy.DeviceId}, 시작 {LocalTime(busy.StartedAt)}).";
            else if (status == 401) message = "서버가 기기 토큰을 받지 않습니다.";
            return new ApiFailure(status, code, message ?? $"서버 오류 {status}", busy);
        }

        static string LocalTime(string iso) =>
            DateTimeOffset.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t)
                ? t.ToLocalTime().ToString("HH:mm") : iso;
    }
}
