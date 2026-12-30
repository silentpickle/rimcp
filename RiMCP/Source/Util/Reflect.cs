#nullable enable
using System.Reflection;

namespace RiMCP.Util
{
    internal static class Reflect
    {
        // Calls a game method found by reflection. The game's own exception is thrown, not the
        // TargetInvocationException that reflection wraps it in, so callers and logs see what failed.
        // Null is what a void method, or one that answers null, gives back.
        public static object? Call(MethodInfo method, object? target, params object?[] args)
        {
            try
            {
                return method.Invoke(target, args);
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException ?? ex;
            }
        }
    }
}
