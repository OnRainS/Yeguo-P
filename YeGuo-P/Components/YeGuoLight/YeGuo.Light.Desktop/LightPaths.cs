using System;
using System.IO;
namespace YeGuo.Light.Desktop
{
    internal static class LightPaths
    {
        internal static string ComponentDirectory
        {
            get
            {
                var root = AppDomain.CurrentDomain.BaseDirectory;
                var component = Path.Combine(root, "Components", "YeGuoLight");
                return Directory.Exists(component) ? component : root;
            }
        }
    }
}
