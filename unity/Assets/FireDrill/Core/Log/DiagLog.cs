using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FireDrill.Core
{
    /// <summary>
    /// Phone diagnostic log (SPEC_MOBILE 8, contracts/schemas/diag_event.schema.json): one JSON object per line,
    /// {schema_version, session, seq, t_s, type, data}. It is a separate file from the run log and the evaluation never
    /// reads it, so the same actions score the same with or without it. Data objects are written like run-log data
    /// (snake_case names, vectors as arrays). A write failure (disk, permissions) turns the log off and keeps the app
    /// running; data that cannot be serialized is a programming error and throws.
    /// </summary>
    public sealed class DiagLog : IDisposable
    {
        private TextWriter _out;
        private readonly Func<double> _clockS;

        /// <param name="clockS">Monotonic seconds (the app's real time since start), written as t_s.</param>
        public DiagLog(TextWriter output, string session, Func<double> clockS)
        {
            if (string.IsNullOrEmpty(session)) throw new ArgumentException("session is required", nameof(session));
            _out = output ?? throw new ArgumentNullException(nameof(output));
            _clockS = clockS ?? throw new ArgumentNullException(nameof(clockS));
            Session = session;
        }

        public string Session { get; }
        /// <summary>Lines written so far (the last seq).</summary>
        public int Count { get; private set; }
        /// <summary>Why the log stopped, or null.</summary>
        public string Error { get; private set; }
        public bool Open => _out != null;

        public void Write(string type, object data = null)
        {
            if (_out == null) return;
            if (string.IsNullOrEmpty(type)) throw new ArgumentException("type is required", nameof(type));
            var line = new JObject
            {
                ["schema_version"] = FireDrillJson.SchemaVersion,
                ["session"] = Session,
                ["seq"] = Count + 1,
                ["t_s"] = Math.Round(_clockS(), 3),
                ["type"] = type,
                ["data"] = EventLog.ToJObject(data),
            };
            try
            {
                _out.WriteLine(line.ToString(Formatting.None));
                Count++;
            }
            catch (Exception e)
            {
                Error = e.Message;
                Dispose();
            }
        }

        public void Dispose()
        {
            try { _out?.Dispose(); }
            catch (Exception) { /* closing a broken file */ }
            _out = null;
        }
    }
}
