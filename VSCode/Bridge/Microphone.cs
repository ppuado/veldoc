using System.Runtime.InteropServices;
using Microsoft.Win32;

static class Microphone
{
    [DllImport("winmm.dll")]
    static extern uint waveInGetNumDevs();

    public static bool Available()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            if (waveInGetNumDevs()==0) return false;
            const string key=@"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
            foreach (var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
                foreach (var suffix in new[]{"",@"\NonPackaged"})
                {
                    using var entry=hive.OpenSubKey(key+suffix);
                    if (entry?.GetValue("Value") is string s && s.Equals("Deny",StringComparison.OrdinalIgnoreCase)) return false;
                }
            using var policy=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy");
            return policy?.GetValue("LetAppsAccessMicrophone") is not 2 && WaveInput.Supported();
        }
        catch {return false;}
    }
}
