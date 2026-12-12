using System;

namespace Kadraj.App
{
    /// <summary>A problem whose message can be shown to the user as it is.</summary>
    sealed class UserException : Exception
    {
        public UserException(string message) : base(message) { }

        /// <summary>"The folder could not be created. (Access denied)", or just the message if it was made for the user.</summary>
        public static string Describe(Exception e, string fallback)
        {
            if (e is UserException) return e.Message;
            // Windows likes to spread its messages over several lines.
            string detail = System.Text.RegularExpressions.Regex.Replace((e.Message ?? "").Trim(), @"\s+", " ");
            return detail.Length == 0 ? fallback : fallback + " (" + detail + ")";
        }
    }
}
