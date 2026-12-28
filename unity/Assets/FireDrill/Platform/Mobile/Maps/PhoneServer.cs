using System;
using System.IO;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Input;
using Newtonsoft.Json;

namespace FireDrill.Platform.Mobile.Maps
{
    /// <summary>
    /// Which server this phone talks to. The laptop's address changes with the network, so it is not baked into the
    /// APK: the menu saves it to persistentDataPath/server.json, which wins over app_config.json.
    /// </summary>
    public sealed class PhoneServer
    {
        public const string FileName = "server.json";

        [JsonProperty(Required = Required.Always)] public string ServerUrl { get; set; }
        [JsonProperty(Required = Required.Always)] public string DeviceId { get; set; }
        [JsonProperty(Required = Required.Always)] public string DeviceToken { get; set; }

        /// <summary>null = no server set yet (the packaged app_config.json is offline).</summary>
        public static PhoneServer Load(AppConfig app, out string error) => Load(app, MobileConfigFiles.OverridePath(FileName), out error);

        public static PhoneServer Load(AppConfig app, string path, out string error)
        {
            error = null;
            if (File.Exists(path))
            {
                try
                {
                    var saved = FireDrillJson.Deserialize<PhoneServer>(File.ReadAllText(path));
                    error = saved == null ? "빈 파일입니다" : saved.Problem();
                    if (error == null) return saved;
                }
                catch (Exception e) when (e is JsonException || e is IOException) { error = e.Message; }
                error = $"{FileName}: {error}";
                return null;
            }
            return app == null || app.Offline ? null
                : new PhoneServer { ServerUrl = app.ServerUrl, DeviceId = app.DeviceId, DeviceToken = app.DeviceToken };
        }

        /// <summary>Why the values cannot be used (Korean), or null.</summary>
        public string Problem()
        {
            if (!Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                return "서버 주소는 http://192.168.0.10:8000 같은 모양이어야 합니다";
            if (string.IsNullOrWhiteSpace(DeviceId)) return "기기 이름을 넣으세요";
            if (string.IsNullOrWhiteSpace(DeviceToken)) return "기기 토큰을 넣으세요";
            foreach (char c in DeviceToken) if (c <= ' ' || c > '~') return "기기 토큰에 쓸 수 없는 글자가 있습니다";
            return null;
        }

        public void Save() => MobileConfigFiles.SaveOverride(FileName, this);
    }
}
