using System;
using System.Collections.Generic;
using UnityEngine;

namespace FireDrill.Platform.Mobile.Input
{
    public enum VolumeKey { Down = 0, Up = 1 }

    public struct VolumeKeyEvent
    {
        public VolumeKey Key;
        public bool Pressed;
        /// <summary>Event time (ms, same clock as <see cref="IVolumeKeySource.NowMs"/>).</summary>
        public long TimeMs;
    }

    /// <summary>Volume key events with their own timestamps. Android: Java plugin (VolumeKeys.java). Tests: fake.</summary>
    public interface IVolumeKeySource
    {
        bool Available { get; }
        long NowMs { get; }
        bool TryDequeue(out VolumeKeyEvent e);
        /// <summary>true = consume the keys so the system volume does not change.</summary>
        void SetCapture(bool on);
    }

    /// <summary>Test and editor stand-in: events are queued by hand, the clock is set by hand.</summary>
    public sealed class FakeVolumeKeys : IVolumeKeySource
    {
        private readonly Queue<VolumeKeyEvent> _queue = new Queue<VolumeKeyEvent>();
        public bool Available => true;
        public long NowMs { get; set; }
        public bool Capture { get; private set; }
        public void SetCapture(bool on) => Capture = on;
        public void Push(VolumeKey key, bool pressed, long tMs) =>
            _queue.Enqueue(new VolumeKeyEvent { Key = key, Pressed = pressed, TimeMs = tMs });
        public bool TryDequeue(out VolumeKeyEvent e)
        {
            if (_queue.Count == 0) { e = default; return false; }
            e = _queue.Dequeue();
            return true;
        }
    }

    /// <summary>Android bridge to com.firedrill.mobile.VolumeKeys (Assets/Plugins/Android/VolumeKeys.java). The Java side
    /// wraps the activity window callback, so no custom Activity or manifest change is needed. Events are polled once
    /// per frame; times are SystemClock.uptimeMillis.</summary>
    public sealed class AndroidVolumeKeys : IVolumeKeySource, IDisposable
    {
        public const string JavaClass = "com.firedrill.mobile.VolumeKeys";
#if UNITY_ANDROID && !UNITY_EDITOR
        private readonly AndroidJavaClass _keys;
#endif
        public bool Available { get; }

        public AndroidVolumeKeys(bool capture)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                _keys = new AndroidJavaClass(JavaClass);
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                    _keys.CallStatic("install", activity);
                _keys.CallStatic("setCapture", capture);
                Available = true;
            }
            catch (Exception e) { Debug.LogError("[Mobile] volume keys unavailable: " + e.Message); }
#endif
        }

        public long NowMs
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (Available) return _keys.CallStatic<long>("now");
#endif
                return (long)(Time.realtimeSinceStartupAsDouble * 1000.0);
            }
        }

        public void SetCapture(bool on)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Available) _keys.CallStatic("setCapture", on);
#endif
        }

        public bool TryDequeue(out VolumeKeyEvent e)
        {
            e = default;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Available) return false;
            long v = _keys.CallStatic<long>("poll");
            if (v < 0) return false;
            e = Decode(v);
            return true;
#else
            return false;
#endif
        }

        /// <summary>Java packs (uptimeMillis &lt;&lt; 2) | (up key ? 2 : 0) | (pressed ? 1 : 0).</summary>
        public static VolumeKeyEvent Decode(long v) => new VolumeKeyEvent
        {
            Pressed = (v & 1) != 0,
            Key = (v & 2) != 0 ? VolumeKey.Up : VolumeKey.Down,
            TimeMs = v >> 2,
        };

        public void Dispose()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _keys?.Dispose();
#endif
        }
    }

    /// <summary>Drains one volume key source per frame and hands the events to every listener (abort, lens
    /// calibration). Listeners keep their own <see cref="LongPressDetector"/> thresholds.</summary>
    public sealed class VolumeKeyHub : MonoBehaviour
    {
        public IVolumeKeySource Source { get; private set; }
        public event Action<VolumeKeyEvent> KeyChanged;
        /// <summary>Raised every frame after the events, with the source clock (ms).</summary>
        public event Action<long> Tick;

        private static VolumeKeyHub _instance;

        /// <summary>The scene's hub, created on first use with the Android source.</summary>
        public static VolumeKeyHub Get(bool capture)
        {
            if (_instance != null) return _instance;
            var hub = new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>();
            hub.Init(new AndroidVolumeKeys(capture));
            return hub;
        }

        public void Init(IVolumeKeySource source)
        {
            Source = source;
            _instance = this;
        }

        public void Pump()
        {
            if (Source == null) return;
            while (Source.TryDequeue(out var e)) KeyChanged?.Invoke(e);
            Tick?.Invoke(Source.NowMs);
        }

        private void Update() => Pump();

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (Source is IDisposable d) d.Dispose();
        }
    }
}
