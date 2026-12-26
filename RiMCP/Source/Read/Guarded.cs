using System;
using Verse;

namespace RiMCP.Read
{
    // Reads of code a mod can replace. One that throws leaves its value out rather than failing the whole
    // reply, and the log says so once.
    internal static class Guarded
    {
        public static T Read<T>(string what, Func<T> read, T otherwise)
        {
            try
            {
                return read();
            }
            catch (Exception ex)
            {
                string failure = "RimMCP could not read " + what + ": " + ex.GetType().Name + ": " + ex.Message;
                Log.WarningOnce(failure + "\n" + ex.StackTrace, failure.GetHashCode());
                return otherwise;
            }
        }
    }
}
