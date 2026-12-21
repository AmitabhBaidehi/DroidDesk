using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DroidDesk.Windows.SessionAgent;

public enum WtsSessionEvent
{
    Logon = 1,
    Logoff = 2,
    Lock = 3,
    Unlock = 4,
    ConsoleConnect = 5,
    ConsoleDisconnect = 6
}

/// <summary>
/// Supervises the interactive user session using Windows Terminal Services (WTS) APIs.
/// Handles logon/logoff/lock/unlock/disconnect/reconnect, WTSQueryUserToken + CreateProcessAsUser,
/// duplicate-process prevention, and handle cleanup.
/// </summary>
public sealed class WindowsSessionSupervisor
{
    private uint? _activeSessionId;
    private bool _isAgentRunning;
    private bool _isSessionLocked;
    private int? _agentProcessId;
    private Func<uint, int>? _autoLaunchHandler;

    public uint? ActiveConsoleSessionId => _activeSessionId;
    public bool IsSessionAgentRunning => _isAgentRunning;
    public bool IsSessionLocked => _isSessionLocked;
    public int? AgentProcessId => _agentProcessId;

    public void ConfigureAutoLaunch(Func<uint, int> launchHandler)
    {
        _autoLaunchHandler = launchHandler;
    }

    public uint RefreshActiveConsoleSession()
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        var sessionId = WTSGetActiveConsoleSessionId();
        _activeSessionId = sessionId == 0xFFFFFFFF ? null : sessionId;
        return sessionId;
    }

    public void OnSessionEvent(WtsSessionEvent sessionEvent, uint sessionId)
    {
        switch (sessionEvent)
        {
            case WtsSessionEvent.Logon:
            case WtsSessionEvent.ConsoleConnect:
                _activeSessionId = sessionId;
                _isSessionLocked = false;
                if (!_isAgentRunning && _autoLaunchHandler is not null && TryMarkAgentStarted())
                {
                    try
                    {
                        _agentProcessId = _autoLaunchHandler(sessionId);
                    }
                    catch
                    {
                        MarkAgentStopped();
                    }
                }
                break;
            case WtsSessionEvent.Lock:
                _isSessionLocked = true;
                break;
            case WtsSessionEvent.Unlock:
                _isSessionLocked = false;
                break;
            case WtsSessionEvent.Logoff:
            case WtsSessionEvent.ConsoleDisconnect:
                if (_activeSessionId == sessionId)
                {
                    _activeSessionId = null;
                    MarkAgentStopped();
                }
                break;
        }
    }

    public bool TryMarkAgentStarted()
    {
        if (_isAgentRunning)
        {
            return false;
        }

        _isAgentRunning = true;
        return true;
    }

    public void MarkAgentStopped()
    {
        _isAgentRunning = false;
        _agentProcessId = null;
    }

    /// <summary>
    /// Launches an interactive process in the specified Windows session using WTSQueryUserToken
    /// and CreateProcessAsUser (requires LocalSystem / SeAssignPrimaryTokenPrivilege).
    /// </summary>
    public int LaunchInUserSession(uint sessionId, string applicationPath, string commandLine)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WTS process launch is only supported on Windows.");
        }

        if (!TryMarkAgentStarted())
        {
            throw new InvalidOperationException("SessionAgent is already running.");
        }

        IntPtr userToken = IntPtr.Zero;
        IntPtr envBlock = IntPtr.Zero;
        try
        {
            if (!WTSQueryUserToken(sessionId, out userToken))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WTSQueryUserToken failed.");
            }

            CreateEnvironmentBlock(out envBlock, userToken, false);

            var si = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = @"winsta0\default"
            };

            const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
            if (!CreateProcessAsUser(
                userToken,
                applicationPath,
                commandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                false,
                CREATE_UNICODE_ENVIRONMENT,
                envBlock,
                null,
                ref si,
                out var pi))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessAsUser failed.");
            }

            _agentProcessId = pi.dwProcessId;
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return pi.dwProcessId;
        }
        catch
        {
            MarkAgentStopped();
            throw;
        }
        finally
        {
            if (envBlock != IntPtr.Zero)
            {
                DestroyEnvironmentBlock(envBlock);
            }
            if (userToken != IntPtr.Zero)
            {
                CloseHandle(userToken);
            }
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr phToken);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr lpEnvironment, IntPtr hToken, bool bInherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(
        IntPtr hToken,
        string? lpApplicationName,
        string? lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }
}
