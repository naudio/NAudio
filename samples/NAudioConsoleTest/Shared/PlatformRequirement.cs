
namespace NAudioConsoleTest.Shared;

/// <summary>
/// Defines the platform requirements that a test, a group of tests or a diagnostic collector requires. <br />
/// It holds an ID of the requested platform(s) and the minimum version that is required.
/// </summary>
public sealed class PlatformRequirement
{
    private readonly Version? version;
    private readonly PlatformRequirementID id;

    public PlatformRequirement(PlatformRequirementID id, Version? version = null)
    {
        this.id = id;
        this.version = version;
    }

    public PlatformRequirement(PlatformRequirementID id, int major, int minor, int build, int revision = 0)
    {
        this.id = id;
        this.version = new(major, minor, build, revision);
    }

    /// <summary>
    /// A placeholder value to specify when the test runs on any platform.
    /// </summary>
    public static readonly PlatformRequirement None = new(PlatformRequirementID.None);

    public Version Version => version ?? new();

    public PlatformRequirementID PlatformID => id;

    /// <summary>
    /// Gets a value whether this <see cref="PlatformRequirement"/> is satisfied
    /// on the currently running .NET runtime distribution.
    /// </summary>
    public bool IsSatisfied
    {
        get
        {
            if (id == PlatformRequirementID.None)
            {
                // Assuming that the test runs anywhere.
                return true;
            }
            else if (id.HasFlag(PlatformRequirementID.Windows) && OperatingSystem.IsWindows())
            {
                return version is null || OperatingSystem.IsWindowsVersionAtLeast(version.Major, version.Minor, version.Build, version.Revision);
            }
            else if (id.HasFlag(PlatformRequirementID.MacOS) && OperatingSystem.IsMacOS())
            {
                return version is null || OperatingSystem.IsMacOSVersionAtLeast(version.Major, version.Minor, version.Build);
            }
            else if (id.HasFlag(PlatformRequirementID.FreeBSD) && OperatingSystem.IsFreeBSD())
            {
                return version is null || OperatingSystem.IsFreeBSDVersionAtLeast(version.Major, version.Minor, version.Build, version.Revision);
            }
            else
            {
                return id.HasFlag(PlatformRequirementID.Linux) && OperatingSystem.IsLinux();
            }
        }
    }
}

/// <summary>
/// Defines the platform requirement IDs that a test, a group of tests or a diagnostic collector requires. <br />
/// The enumeration supports ORing its constants, which it indicates that a multiple of platforms are supported. <br />
/// When <see cref="None"/> is defined, the test can run on any platform.
/// </summary>
[Flags]
public enum PlatformRequirementID : byte
{
    None = 0,
    Windows = 1 << 0,
    MacOS = 1 << 1,
    Linux = 1 << 2,
    FreeBSD = 1 << 3
}