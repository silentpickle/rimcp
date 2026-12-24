namespace RiMCP.Command
{
    // Says when the clock has been held long enough with nobody at the game.
    internal sealed class HoldTimer
    {
        private readonly float graceSeconds;
        private float? since;

        public HoldTimer(float graceSeconds)
        {
            this.graceSeconds = graceSeconds;
        }

        public bool Step(bool held, bool playerPresent, float now)
        {
            if (!held)
            {
                since = null;
                return false;
            }
            if (since == null || playerPresent)
            {
                since = now;
            }
            return now - since.Value >= graceSeconds;
        }
    }
}
