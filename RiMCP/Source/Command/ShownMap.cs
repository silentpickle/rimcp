using System;
using Verse;

namespace RiMCP.Command
{
    // The game's order tools act on the map shown in game. This names another as the shown one for a single call. The
    // game's own setter would also move the camera and the sound over; the player sees nothing of this.
    internal static class ShownMap
    {
        public static void During(Map map, Action call)
        {
            Game game = Current.Game;
            sbyte shown = game.currentMapIndex;
            game.currentMapIndex = (sbyte)game.Maps.IndexOf(map);
            try
            {
                call();
            }
            finally
            {
                game.currentMapIndex = shown;
            }
        }
    }
}
