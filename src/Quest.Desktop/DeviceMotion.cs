using System.Runtime.InteropServices;

namespace Quest.Desktop;

/// <summary>Whether the desktop asks apps not to animate (Windows: Accessibility, Visual effects, Animation effects).</summary>
internal static partial class DeviceMotion
{
    private const uint GetClientAreaAnimation = 0x1042;

    public static bool IsReduced =>
        OperatingSystem.IsWindows() && SystemParametersInfo(GetClientAreaAnimation, 0, out var animate, 0) && animate == 0;

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}
