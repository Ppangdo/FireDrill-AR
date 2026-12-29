using System.Linq;
using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;

namespace FireDrill.Platform.Mobile.App
{
    /// <summary>The screens the instructor sees with the phone in the hand (L4 4.1): menu, student number, reservation,
    /// result. Buttons only, no keyboard. The alignment itself is drawn by MobilePlatform.</summary>
    internal sealed class HandheldScreens
    {
        readonly PhoneShell _shell;
        GUIStyle _title;

        public HandheldScreens(PhoneShell shell) => _shell = shell;

        float Scale(float height) => Mathf.Max(1f, height / _shell.Config.Handheld.GuiReferenceHeight);
        const float DoorBarH = 90; // the row of buttons of the door position check
        static Rect MenuRect(float w, float h) => new Rect(w - 170, h - 80, 150, 60);

        /// <summary>A floor tap must not go through the menu button of the alignment screen.</summary>
        public bool OnButton(Vector2 gui)
        {
            float scale = Scale(Screen.height);
            float w = Screen.width / scale, h = Screen.height / scale;
            if (_shell.DoorsOn) return gui.y > h - DoorBarH;
            return _shell.State == PhoneState.Align && MenuRect(w, h).Contains(gui);
        }

        /// <param name="width">Screen size in pixels.</param>
        public void Draw(float width, float height)
        {
            float scale = Scale(height);
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            GUI.skin.box.wordWrap = GUI.skin.label.wordWrap = true;
            _title ??= new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            float w = width / scale, h = height / scale;
            switch (_shell.State)
            {
                case PhoneState.Menu: Menu(w, h); break;
                case PhoneState.Align: if (GUI.Button(MenuRect(w, h), "메뉴")) _shell.ToMenu(); break;
                case PhoneState.Student: Student(w, h); break;
                case PhoneState.Reserve: Reserve(w, h); break;
                case PhoneState.Result: Result(w, h); break;
                case PhoneState.FieldCheck: if (_shell.DoorsOn) Doors(w, h); break;
            }
            GUI.matrix = matrix;
        }

        void Background(float w, float h, string title)
        {
            GUI.color = new Color(0, 0, 0, 0.8f);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(20, 12, w - 40, 32), title, _title);
        }

        void Message(float w, float y)
        {
            if (_shell.Message.Length > 0) GUI.Box(new Rect(20, y, w - 40, 44), _shell.Message);
        }

        void Menu(float w, float h)
        {
            var map = _shell.Map;
            Background(w, h, $"{map.Bundle.Name} v{map.Map.Version}");
            var server = _shell.Server;
            string line = _shell.Aligned ? "맵 정렬: 되어 있음" : "맵 정렬: 아직 안 함 (훈련을 누르면 먼저 정렬합니다)";
            line += "\n서버: " + (server.Online ? "연결됨" : server.Mode == ServerMode.Connecting ? "연결하는 중…" : "닿지 않음");
            int left = server.Outbox?.Entries.Count ?? 0;
            if (left > 0) line += $"\n서버로 보낼 지난 훈련: {left}개";
            var refused = server.Outbox?.Entries.FirstOrDefault(e => e.Rejected != null);
            if (refused != null) line += "\n서버가 받지 않은 기록이 있습니다. 폰에 그대로 있습니다.";
            GUI.Box(new Rect(20, 56, w - 40, 110), line);
            var blocked = _shell.Blocked();
            if (blocked != null) GUI.Box(new Rect(20, 174, w - 40, 44), blocked);

            float bw = (w - 60) / 2;
            if (GUI.Button(new Rect(20, 232, bw, 110), "훈련")) _shell.StartTraining();
            GUI.enabled = _shell.Aligned;
            if (GUI.Button(new Rect(40 + bw, 232, bw, 110), "다시 정렬")) _shell.Realign();
            GUI.enabled = true;
            float sw = (w - 100) / 4;
            if (GUI.Button(new Rect(20, 360, sw, 80), "현장 확인\n보행 정확도")) _shell.StartCheck(PhoneShell.Check.Walk);
            if (GUI.Button(new Rect(40 + sw, 360, sw, 80), "현장 확인\n케이스 렌즈 조정")) _shell.StartCheck(PhoneShell.Check.Lens);
            if (GUI.Button(new Rect(60 + 2 * sw, 360, sw, 80), "현장 확인\n문 위치 검사")) _shell.StartCheck(PhoneShell.Check.Doors);
            if (GUI.Button(new Rect(80 + 3 * sw, 360, sw, 80), "맵 바꾸기")) _shell.ChangeMap();
        }

        /// <summary>Door positions: the camera stays visible, a crosshair, one line on top and the buttons below.</summary>
        void Doors(float w, float h)
        {
            var check = _shell.Doors;
            string text;
            if (check.Door == null) text = "이 맵에는 문이 없습니다.";
            else
            {
                text = $"문: {check.Name(check.Door)}";
                if (check.NearAnchor(check.Door)) text += "  (A·B와 가까워 전체 평균에서 뺍니다)";
                text += check.Next.HasValue ? $"\n실제 {FloorMapLabels.Of(check.Next.Value)}에 + 를 맞추고 화면을 누르세요"
                    : check.MeanCm(check.Door.Id) is float door ? $"\n이 문 평균 {door:F1} cm" : "\n잰 점이 없습니다.";
            }
            if (_shell.Message.Length > 0) text += "\n" + _shell.Message;
            if (check.MeanCm() is float all) text += $"\n전체 평균 {all:F1} cm";
            GUI.Box(new Rect(10, 10, w - 20, 92), text);

            if (check.Next.HasValue)
            {
                var colour = GUI.color;
                GUI.color = Color.yellow;
                GUI.DrawTexture(new Rect(w / 2 - 24, h / 2 - 1, 48, 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(w / 2 - 1, h / 2 - 24, 2, 48), Texture2D.whiteTexture);
                GUI.color = colour;
            }
            float bw = (w - 100) / 4, y = h - DoorBarH + 10;
            if (GUI.Button(new Rect(20, y, bw, 70), "메뉴")) _shell.EndDoors();
            GUI.enabled = check.Door != null;
            if (GUI.Button(new Rect(40 + bw, y, bw, 70), "이 문 다시")) check.Choose(check.Door);
            if (GUI.Button(new Rect(60 + 2 * bw, y, bw, 70), "다음 문")) check.ChooseNext();
            GUI.enabled = check.Next.HasValue;
            if (GUI.Button(new Rect(80 + 3 * bw, y, bw, 70), "이 점 건너뛰기")) check.Skip();
            GUI.enabled = true;
        }

        void Student(float w, float h)
        {
            var max = _shell.Config.Participant;
            var s = _shell.Student;
            string Show(int v) => v > 0 ? v.ToString() : "_";
            Background(w, h, $"학생 번호   {Show(s.Grade)}학년 {Show(s.Class)}반 {Show(s.Number)}번");
            const float cell = 40, gap = 4;
            float y = 50;
            y = Numbers("학년", s.Grade, max.MaxGrade, y, w, cell, gap, v => _shell.Student = _shell.Student.WithGrade(v));
            y = Numbers("반", s.Class, max.MaxClass, y, w, cell, gap, v => _shell.Student = _shell.Student.WithClass(v));
            Numbers("번호", s.Number, max.MaxNumber, y, w, cell, gap, v => _shell.Student = _shell.Student.WithNumber(v));
            Message(w, h - 126);
            if (GUI.Button(new Rect(20, h - 74, 150, 60), "메뉴")) _shell.ToMenu();
            GUI.enabled = _shell.Student.InRange(max);
            if (GUI.Button(new Rect(190, h - 74, w - 210, 60), "확인: 훈련 예약")) _shell.Reserve();
            GUI.enabled = true;
        }

        /// <summary>A label and buttons 1..max in as many columns as fit; the chosen one is marked.</summary>
        static float Numbers(string label, int chosen, int max, float y, float w, float cell, float gap, System.Action<int> choose)
        {
            const float left = 80;
            int perRow = Mathf.Clamp(Mathf.FloorToInt((w - left - 20 + gap) / (46 + gap)), 1, 20);
            float cw = Mathf.Min(90, (w - left - 20 - (perRow - 1) * gap) / perRow);
            GUI.Label(new Rect(20, y + 8, left - 20, cell), label);
            var colour = GUI.backgroundColor;
            for (int i = 0; i < max; i++)
            {
                GUI.backgroundColor = i + 1 == chosen ? Color.yellow : colour;
                if (GUI.Button(new Rect(left + i % perRow * (cw + gap), y + i / perRow * (cell + gap), cw, cell), (i + 1).ToString())) choose(i + 1);
            }
            GUI.backgroundColor = colour;
            return y + ((max - 1) / perRow + 1) * (cell + gap) + 6;
        }

        void Reserve(float w, float h)
        {
            Background(w, h, "훈련 준비");
            Message(w, h / 2 - 50);
            if (GUI.Button(new Rect(20, h - 74, 200, 60), "취소")) _shell.CancelReserve();
        }

        void Result(float w, float h)
        {
            var r = _shell.Result;
            Background(w, h, "결과: " + (r == null ? "없음" : Evaluator.OutcomeName(r.Outcome)));
            float y = 52;
            if (r?.Evaluation != null && r.Outcome != Outcome.Aborted)
            {
                GUI.Label(new Rect(20, y, w - 40, 32), $"총점 {r.Evaluation.TotalPct}%", _title);
                y += 36;
                var items = r.Evaluation.Items;
                float col = (w - 60) / 2;
                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    string name = _shell.Boot.Config.Evaluation.Items.FirstOrDefault(x => x.Id == item.Id)?.Name ?? item.Id;
                    string points = item.Grade == Grade.Na ? "" : $"  {item.Points:0.#} / {item.Max:0.#}";
                    string grade = item.Grade.ToString().ToLowerInvariant();
                    if (_shell.Boot.Config.Runtime.Ui.Grades.TryGetValue(grade, out var word)) grade = word;
                    GUI.Label(new Rect(20 + i % 2 * (col + 20), y + i / 2 * 30, col, 28), $"{name}: {grade}{points}");
                }
                y += (items.Count + 1) / 2 * 30 + 6;
                if (r.Text != null) GUI.Label(new Rect(20, y, w - 40, h - y - 140), r.Text.Summary);
            }
            else GUI.Label(new Rect(20, y, w - 40, 60), r != null && r.Outcome == Outcome.Aborted
                ? "중간에 멈춘 훈련이라 점수를 매기지 않습니다." : "이 훈련은 평가하지 못했습니다. 기록은 남아 있습니다.");
            GUI.Box(new Rect(20, h - 126, w - 40, 44), _shell.UploadLine);
            if (GUI.Button(new Rect(20, h - 74, 200, 60), "메뉴")) _shell.ToMenu();
            if (GUI.Button(new Rect(240, h - 74, w - 260, 60), "다음 학생")) _shell.NextStudent();
        }
    }
}
