using System;

namespace Kadraj.Capture
{
    /// <summary>
    /// For tests: "file:C:\video.mp4" stands for a camera that plays this video and is unplugged at its end, and
    /// "file:C:\voice.wav" for a microphone into which somebody says that, and nothing afterwards.
    ///
    /// Only when Kadraj was started for a test. Which camera and which microphone were used last is in the settings, and a file
    /// named there may lie on another computer: Windows would introduce itself there with the name of the user.
    /// </summary>
    static class PretendDevice
    {
        const string Prefix = "file:";
        /// <summary>
        /// A camera that a slow computer cannot keep up with gives the rest of its film later. Otherwise it catches up, and what has
        /// come late fills the time in which the film has no pictures.
        /// </summary>
        internal static bool KeepsGaps;

        public static bool IsAllowed;

        /// <summary>The file that stands for this device; null = it is a real one, or none at all.</summary>
        public static string FileOf(string id)
        {
            return IsAllowed && id != null && id.StartsWith(Prefix, StringComparison.Ordinal) ? id.Substring(Prefix.Length) : null;
        }
    }
}
