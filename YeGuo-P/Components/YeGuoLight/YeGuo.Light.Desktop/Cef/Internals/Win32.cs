using System;
using System.Runtime.InteropServices;

namespace Yeguo.Cef.Internals
{
    internal static class Win32
    {
        [DllImport("user32.dll")]
        public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
    }
}
