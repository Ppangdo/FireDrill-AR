using UnityEditor;
using UnityEditor.Build;

namespace FireDrill.Platform.Mobile.Editor
{
    public sealed class HandModelAssets : BuildPlayerProcessor
    {
        public override void PrepareForBuild(BuildPlayerContext context)
        {
            if (context.BuildPlayerOptions.target == BuildTarget.Android)
                context.AddAdditionalPathToStreamingAssets("Assets/FireDrill/Platform/Mobile/Hands/hand_landmarker.task.bytes", "hand_landmarker.task");
        }
    }
}