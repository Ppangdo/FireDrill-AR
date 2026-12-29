using System;
using System.Text.RegularExpressions;
using FireDrill.Runtime;

namespace FireDrill.Platform.Mobile.App
{
    /// <summary>Grade, class and number of one student (D6, L4 4.8). Only sent to the server with the session: never
    /// logged and never written to the phone.</summary>
    public readonly struct StudentNumber : IEquatable<StudentNumber>
    {
        /// <summary>I12: what the server accepts (contracts/schemas/participant_code.schema.json, input).</summary>
        static readonly Regex Input = new Regex(@"^\s*(\d{1,2})\s*-\s*(\d{1,2})\s*-\s*(\d{1,2})\s*$", RegexOptions.ECMAScript);

        /// <summary>0 = not chosen yet.</summary>
        public readonly int Grade, Class, Number;

        public StudentNumber(int grade, int cls, int number) { Grade = grade; Class = cls; Number = number; }

        public bool Complete => Grade > 0 && Class > 0 && Number > 0;
        /// <summary>"2-3-7", the form the server stores.</summary>
        public string Code => $"{Grade}-{Class}-{Number}";

        public StudentNumber WithGrade(int v) => new StudentNumber(v, Class, Number);
        public StudentNumber WithClass(int v) => new StudentNumber(Grade, v, Number);
        public StudentNumber WithNumber(int v) => new StudentNumber(Grade, Class, v);

        /// <summary>The next student of the class; after the last number the instructor chooses again.</summary>
        public StudentNumber Next(MobileRuntimeConfig.ParticipantSettings max) =>
            WithNumber(Number > 0 && Number < max.MaxNumber ? Number + 1 : 0);

        public bool InRange(MobileRuntimeConfig.ParticipantSettings max) =>
            Complete && Grade <= max.MaxGrade && Class <= max.MaxClass && Number <= max.MaxNumber;

        public static bool TryParse(string text, out StudentNumber student)
        {
            var m = Input.Match(text ?? "");
            student = m.Success ? new StudentNumber(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : default;
            return m.Success && student.Complete;
        }

        public bool Equals(StudentNumber o) => (Grade, Class, Number) == (o.Grade, o.Class, o.Number);
        public override bool Equals(object o) => o is StudentNumber s && Equals(s);
        public override int GetHashCode() => (Grade, Class, Number).GetHashCode();
    }
}
