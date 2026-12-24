using System;
using Verse;

namespace RiMCP.Command
{
    // The window an agent reads. The game makes an inspect tab's window anew whenever it starts to draw
    // the tab, so that one is looked up each time. Why: docs/DESIGN.md#any-window
    internal sealed class WindowHandle
    {
        private readonly Func<Window> find;
        private readonly Func<bool> open;
        private readonly Func<Type> drawer;

        public WindowHandle(Window window) : this(() => window, () => window.IsOpen, window.GetType)
        {
        }

        public WindowHandle(Func<Window> find, Func<bool> open, Func<Type> drawer)
        {
            this.find = find;
            this.open = open;
            this.drawer = drawer;
        }

        // Null while the game has yet to draw it.
        public Window Now
        {
            get { return find(); }
        }

        // Whether it is there to be read, now or once the game has drawn it.
        public bool IsOpen
        {
            get { return open(); }
        }

        // Whose code draws it.
        public Type Drawer
        {
            get { return drawer(); }
        }
    }
}
