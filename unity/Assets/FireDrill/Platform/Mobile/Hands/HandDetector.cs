using System;
using Unity.Collections;
using UnityEngine;

namespace FireDrill.Platform.Mobile
{
    // Conversion storage is borrowed until the callback is acknowledged by poll().
    sealed class HandDetector : IDisposable
    {
        readonly AndroidJavaObject bridge;
        NativeArray<float> output;
        readonly jvalue[] args = new jvalue[5];
        readonly IntPtr submit, poll;
        public NativeArray<float> Result => output;

        public HandDetector()
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            bridge = new AndroidJavaObject("com.firedrill.mobile.hands.HandBridge", activity);
            output = new NativeArray<float>(65, Allocator.Persistent);
            var local = AndroidJNI.NewDirectByteBuffer(output.Reinterpret<byte>(sizeof(float)));
            try
            {
                var bind = AndroidJNI.GetMethodID(bridge.GetRawClass(),"bind","(Ljava/nio/ByteBuffer;)V");
                AndroidJNI.CallVoidMethod(bridge.GetRawObject(),bind,new[]{new jvalue { l = local }});
            }
            finally { AndroidJNI.DeleteLocalRef(local); }
            submit = AndroidJNI.GetMethodID(bridge.GetRawClass(),"submit","(Ljava/nio/ByteBuffer;IIJJ)V");
            poll = AndroidJNI.GetMethodID(bridge.GetRawClass(),"poll","()J");
        }

        public void Submit(NativeArray<byte> rgba, int width, int height, long id, long time)
        {
            args[0].l = AndroidJNI.NewDirectByteBuffer(rgba);
            args[1].i = width; args[2].i = height; args[3].j = id; args[4].j = time;
            try { AndroidJNI.CallVoidMethod(bridge.GetRawObject(),submit,args); }
            finally { AndroidJNI.DeleteLocalRef(args[0].l); }
        }
        public long Poll() => AndroidJNI.CallLongMethod(bridge.GetRawObject(),poll,Array.Empty<jvalue>());
        /// <summary>No result arrived in time: forget the outstanding frame so the pipeline continues.</summary>
        public void Abandon() => bridge.Call("abandon");
        // close() detaches the result buffer on the Java side before it is freed here.
        public void Dispose() { bridge.Call("close"); bridge.Dispose(); output.Dispose(); }
    }
}