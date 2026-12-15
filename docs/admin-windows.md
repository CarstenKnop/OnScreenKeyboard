# Typing into windows that run as administrator

For maintainers. Windows blocks input from normal programs to programs that run as administrator (an elevated
PowerShell, Task Manager, Registry Editor). The keyboard gets past that block the way Windows' own accessibility
tools do: with UI access. This page describes how that works here, what setup and the uninstaller do, how to
check an installation, and the risks that remain. Acceptance test: type into an Administrator PowerShell window,
and the text arrives.

## How Windows grants UI access

Windows gives a program UI access only when all four of these hold:

1. **The manifest asks for it:** `uiAccess="true"`, with the level staying `asInvoker`, so no prompt appears.
   Here that is the App project's MSBuild property `UiAccess=true`, which selects `app.uiaccess.manifest` and
   defines the compile constant `UIACCESS`. Only `installer/Setup` builds it.
2. **The program file is signed** with an Authenticode signature that chains to a certificate in the PC's
   trusted roots, `Cert:\LocalMachine\Root`. The user's own root store (`Cert:\CurrentUser\Root`) is not enough,
   although `Get-AuthenticodeSignature` then says Valid.
3. **The program file lies under `C:\Program Files`.** Windows compares the path only and does not look at the
   folder's permissions, so the install folder must never be made writable for normal users.
4. **The shell starts it:** ShellExecute, a shortcut, Explorer, the `Run` key at sign-in. `CreateProcess` and
   .NET's `Process.Start` with `UseShellExecute=false` (the .NET default) fail with error 740. When condition 2
   or 3 fails, ShellExecute fails with error 8235 ("A referral was returned from the server") and no process
   starts at all.

What the keyboard then is (measured on Windows 11 build 26300):

- For an administrator under UAC it runs at **High integrity (0x3000) with the limited token** (elevation
  type Limited: it is not elevated). For a standard user it runs at Medium integrity with UI access (0x2010).
- Normal programs can send it only the messages it lets through Windows' message filter (UIPI):
  `OnScreenKeyboard.ShowKeyboard` on its hidden window `OnScreenKeyboard.Messages` (so the Start menu or a second
  start can show it), `WM_SETTINGCHANGE`, `WM_DISPLAYCHANGE` and `TaskbarCreated` on the keyboard window and the
  docked bar, and Explorer's tray and appbar messages. `OnScreenKeyboard.Exit` is not let through: only setup's
  administrator part (or the keyboard's own tray menu) can close the installed keyboard.
- Normal programs cannot drive it with `SendInput` or UI Automation. Whether touch input injected by a normal
  program reaches it is checked after installation (`TouchTest --installed --tests uipi`, below).
- Its topmost window sits above the Start menu and the taskbar.

## The two builds

| | Development build | Signed build |
|---|---|---|
| Built by | `dotnet build`, the tests, the harness | `installer/Setup` only |
| Manifest | `app.manifest`, `uiAccess="false"` | `app.uiaccess.manifest`, `uiAccess="true"` |
| Starts | anywhere | only signed, trusted and under Program Files, through the shell |
| Command line | every option | `--hidden` only; everything else is ignored and named in the start-up log, and the test options are not compiled in |
| Start-up rules | written to the log only | carried out (see the start-up log below) |

Never debug with UI access on. Both builds harden the start: the search for DLLs loaded by name is limited to
the program folder and System32 (`SetDefaultDllDirectories` and `SetDllDirectory("")` as the first statements of
`Main`, and `DefaultDllImportSearchPaths(System32)` on every assembly with P/Invoke), the current directory
becomes the program folder, and start-up hooks are switched off (`StartupHookSupport=false`, so
`System.StartupHookProvider.IsSupported` is false in `OnScreenKeyboard.runtimeconfig.json`). The payload has no
`createdump.exe`, so the .NET runtime cannot write a crash dump that holds what was typed.

## The one-time certificate

Every build of the signed setup runs `tools/ReleaseSigner`, which:

1. makes a new self-signed certificate, subject `CN=On-Screen Keyboard (self-signed on this PC)` (no personal
   data), RSA 3072, not a certificate authority (CA=false), key usage digital signature, extended key usage code
   signing only, valid for 100 years from the day before;
2. keeps it in the build user's `Cert:\CurrentUser\My`, with a private key in the user's key store that can only
   sign and that the key store does not export;
3. signs `OnScreenKeyboard.exe` and `Uninstall.exe` with signtool (SHA-256, no timestamp: the build works
   offline, and the signatures stay valid for as long as the certificate);
4. checks both signatures, writes the public certificate (`certificate.cer`, which setup carries as a resource),
   and deletes the certificate and its private key again, from the store and from the disk, also when a step
   fails or Ctrl+C is pressed once. A run that is killed (or gets a second Ctrl+C), or whose delete fails (it then
   says so and fails), leaves them behind; the next run removes them.

Once the key is gone, the certificate can sign nothing more. A PC that trusts it trusts the two signed files of
that one release, and anything else that was signed with the key while it existed (see Risks that remain). Each
release has its own certificate: an update trusts the new one and then removes the previous one, and the removal
of the keyboard removes the last one.

Only the two program files carry the release's signature. The keyboard's own seven DLLs
(`OnScreenKeyboard.dll`, `OnScreenKeyboard.Core.dll` and the others) are not signed at all, and the files of the
.NET runtime carry Microsoft's signatures. Windows checks the signature of the program file only, so all of them
are protected by the folder's permissions alone. Setup itself is not signed.

## What setup and the uninstaller do

Setup and the uninstaller start with the user's own rights (`asInvoker`). For the machine-wide steps only, they
start their administrator part with "Run as administrator" (ShellExecute with the verb `runas`, working directory
System32), so Windows asks once. Setup starts it from a copy of its own file in a new folder,
`%TEMP%\OnScreenKeyboard-Setup-<32 hexadecimal digits>` (a folder that is there already is never used; the file
keeps its name), never from the folder setup was run from, often the Downloads folder: before setup's own code
runs, the .NET Framework reads `<program>.config` from the program's folder, and such a file could make it load
code from there with administrator rights. Setup deletes that folder once the administrator part has ended. So
the administrator prompt names the copy. The uninstaller starts its administrator part from where it is,
normally `C:\Program Files\OnScreenKeyboard`, which only administrators can change. Both parts make System32
their current directory at once: a folder that is a program's current directory cannot be renamed, and the
uninstaller renames the program folder. The keyboard is always started from the part with the user's rights,
never from the administrator part.

**Setup, the part with the user's own rights:**

- refuses to run from a network drive or network folder, also one reached through a link: its part with
  administrator rights comes from its own program file, and a file on the network can be changed by others. It
  says "Setup cannot run from a network drive or network folder (<folder>). Copy <file> to a folder on this PC that
  only you can change (your Downloads folder, say), and run it from there." It runs once per session (mutex
  `Local\OnScreenKeyboard.Setup`, shared with the uninstaller; a second start ends with 1618);
- notes whether a keyboard runs;
- starts the administrator part and waits for it;
- then removes the copy version 0.1 installed for this user only (`%LOCALAPPDATA%\Programs\OnScreenKeyboard`,
  its HKCU entry in Settings > Apps, its Start menu shortcut), after closing its keyboard;
- writes or removes the user's start-up entry (HKCU `Run`, value `OnScreenKeyboard` =
  `"C:\Program Files\OnScreenKeyboard\OnScreenKeyboard.exe" --hidden`, and its `StartupApproved` value) and the
  desktop shortcut. A desktop item named `On-Screen Keyboard.lnk` that is not a shortcut into the program folder
  (or into the folder of version 0.1) is never replaced or deleted: with the desktop shortcut chosen, setup then
  makes none and writes to its log that it left the item alone;
- starts the keyboard through the shell: shown when "Open the keyboard when setup has finished" is ticked,
  otherwise hidden if one ran before.
- After a failure it starts again whatever keyboard it had closed.

When setup runs as administrator already, the machine-wide part runs in the same process, but only when setup
runs as the user who is signed in on this screen (the account of the shell, Explorer); the keyboard is then
started through Explorer, so that it does not run as administrator. Started as administrator in any other way,
setup changes nothing and ends with 1603, with a message for the case:

- as the system account (SYSTEM; deployment tools often run programs that way): "Setup was started as the system
  account (SYSTEM), by a deployment tool, say. It cannot run that way: it sets the keyboard up for the user who
  runs it (the start-up entry and the desktop shortcut). Start setup on the desktop of the user who will use the
  keyboard (double-click it there): Windows then asks for an administrator's approval or password itself. Nothing
  was changed."
- in a session without a Windows desktop (while Explorer restarts, say): "Setup runs as administrator, but found no
  Windows desktop (Explorer) in this session. Start setup on the desktop of the user who will use the keyboard
  (double-click it there): Windows then asks for an administrator's approval or password itself. Nothing was
  changed."
- when the account of the desktop cannot be read: "Setup runs as administrator, but could not tell which user is
  signed in to Windows on this screen. Start setup normally (double-click it): Windows then asks for an
  administrator's approval or password itself. Nothing was changed."
- under another account than the one signed in on this screen (a standard user's "Run as administrator" with an
  administrator's password): "Setup runs as administrator, but not as the user who is signed in to Windows on this
  screen. Start setup normally (double-click it): Windows then asks for an administrator's approval or password
  itself. Nothing was changed."

The uninstaller says the same in its own words. So setup and the uninstaller cannot be deployed as SYSTEM (with
Intune, Configuration Manager or a similar tool): they also set up, or remove, the start-up entry and the desktop
shortcut of the user who runs them, and SYSTEM is no such user. Run them as the user who will use the keyboard, on
that user's desktop.

**The administrator part** (`/elevated /install` or `/elevated /uninstall`, then nothing, `/quiet`, or
`/parent <pid> /report-to <window>`; anything else ends it with 1603, and so does a start without administrator
rights):

- never touches the user's own places (HKCU, `%TEMP%`, `%APPDATA%`): it may run as another account, when a
  standard user typed an administrator's password;
- first switches on SeDebugPrivilege, so that it can open the processes of other accounts: setup's window, when a
  standard user typed an administrator's password, and programs that other users run from the program folder (a
  failure is only logged). It sets `ProgramData` and `ALLUSERSPROFILE` in its own environment from the value
  `ProgramData` under `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList`, with `%SystemDrive%` taken
  from the drive of System32: Windows finds the Start menu for everyone through `%ProgramData%`, and the
  administrator part gets its environment from the account's own settings, which the account's programs can
  change;
- holds the machine-wide lock `Global\OnScreenKeyboard.Setup.Machine` while it works (made so that only
  Administrators and SYSTEM may open it), so that the setups and uninstallers of several users never do their
  machine-wide steps at the same time. It waits up to 5 s for the lock, then ends with 1618: "Setup is already
  running for another user of this PC (or the uninstaller is). Wait until it has finished, then try again." A
  program of any user that made the lock first can keep setup out in this way, until that program ends;
- refuses to install, before it changes anything, when the Start menu for everyone is not inside ProgramData on
  the Windows drive (the uninstaller then leaves the Start menu alone);
- closes the keyboards that run from the program folder or its `.old` and `.new` folders (it posts
  `OnScreenKeyboard.Exit` and waits up to 10 s) and fails with exit code 2 if a program from there still runs.
  The message names what runs: the keyboard (with how to close it from its tray icon), "The uninstaller window is
  open (Uninstall.exe). Close it", any other program by name and folder, and in other words a program that runs
  in another session. Processes of its own program file are not waited for: the uninstaller's window and its
  administrator part both run `Uninstall.exe` from the program folder. Nor is an uninstaller (`Uninstall.exe`)
  whose program file is gone from the path Windows names for it. Windows keeps naming the path a program was
  started from, also after its folder was renamed, so the window of an uninstaller that has finished seems to run
  from the program folder after the removal has moved that folder aside. Every other program counts also then: a
  keyboard that still runs from a folder that was moved aside is asked to close and waited for;
- removes the certificates on the pending list (below), and deletes the program folders that earlier removals
  moved aside (`OnScreenKeyboard.removing-<32 hexadecimal digits>`; a link among them is deleted itself, never
  followed);
- extracts the program files from its own resource into `C:\Program Files\OnScreenKeyboard.new`;
- checks the carried certificate (our subject, self-signed, CA=false, code signing only) and, unless
  `LocalMachine\Root` has it already, puts it on the pending list and then adds it there; then it checks both
  program files with WinVerifyTrust and their signer's thumbprint (exit code 3 on failure);
- swaps the folders (the previous version goes to `.old` and comes back if anything fails), writes the Start
  menu shortcut for everyone, writes the entry in Settings > Apps last (HKLM, 64-bit view, with the value
  `CertificateThumbprint`), and then crosses the new certificate off the pending list. A program that has the
  program folder itself as its current folder (a command prompt, say) keeps the previous version from moving to
  `.old`. Then nothing has been replaced, and setup ends with 1603: "Setup could not replace the installed version:
  a program has C:\Program Files\OnScreenKeyboard as its current folder (a command prompt, say). Close that program
  or switch it to another folder, then try again. The installed version stays as it is." A window that only shows
  the folder (Explorer) does not stop the swap. An open file in the folder does, with the general message "Could
  not replace the files in C:\Program Files\OnScreenKeyboard (...) Close any program or window that uses them, then
  try again.";
- then removes the previous release's certificate from `LocalMachine\Root` (the exact thumbprint from the old
  entry, and only one with our subject); if that fails, the certificate goes on the pending list;
- sends its progress and messages to setup's window as `WM_COPYDATA`, only to a window of the `/parent` process
  whose program file has the same content (SHA-256) as its own, since setup runs it from a copy, and writes no
  log file.

**The pending list** is the value `PendingCertificateThumbprints` (REG_SZ: upper-case thumbprints separated by
`;`) in the key of the entry, `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OnScreenKeyboard`. It
names the keyboard's certificates that may be in `LocalMachine\Root` although the entry does not name them. Setup
writes a thumbprint there before it adds the certificate to the trusted roots (when that cannot be written, it
adds nothing), and crosses it off once the entry names it or once the certificate is removed again; a certificate
whose removal failed goes on the list as well. The uninstaller puts the recorded certificate on the list before it
deletes the entry, and crosses it off once the certificate is removed from the trusted roots. Every administrator
part, of setup and of the uninstaller, removes the listed certificates before it touches the program files, except
the one in `CertificateThumbprint` (that one only leaves the list), and keeps on the list what it could not remove.
So when an install fails after its certificate was added, it removes the certificate again; when that fails, or the
run is cut short (it is killed, or the power goes), the certificate stays trusted until the next run of setup or of
the uninstaller removes it. A first install that is rolled back leaves no key behind, unless a certificate is still
listed. A key that holds only this value is not an installation: it has no `DisplayName` (Settings > Apps does not
list it), and setup goes by `DisplayVersion` and the program file. When an install fails and its new files cannot
be moved out of the program folder again, they stay, the key names their certificate from then on, and the
certificate of the previous release goes on the list.

**The uninstaller** does the same in reverse. Its administrator part removes the listed certificates, closes the
keyboards, and then first renames the program folder, to `OnScreenKeyboard.removing-<32 hexadecimal digits>` in
`C:\Program Files`. Programs that run from the folder (its own two processes) do not stop that, and neither does a
window that shows the folder (Explorer), but an open file, or a folder in it that a program or window has open (as
its current directory, say), does, and so does a program that has the program folder itself as its current
directory (a command prompt, say). Then nothing has been removed yet: it ends with 1603 and a message that names
what is in use, where it can tell ("Could not remove On-Screen Keyboard: <path> is in use. Close the program or
window that uses it, then try again. Nothing was removed."; for the program folder itself: "Could not remove
On-Screen Keyboard: a program has C:\Program Files\OnScreenKeyboard as its current folder (a command prompt, say).
Close that program or switch it to another folder, then try again. Nothing was removed."), and a keyboard that ran
before is started again, hidden. After the rename come the two steps that can fail. It puts the recorded
certificate on the pending list, then deletes the entry (the whole key when the list is empty; otherwise value by
value, `CertificateThumbprint` last, and the key keeps nothing but the list). If one of them fails, the folder is
renamed back, so that the removal can be started again: the Start menu shortcut and the trust stay, and the entry
still names the certificate, so the next run only crosses it off the list. Only then come the steps that cannot be
undone, and they never stop the removal (a failure is only logged). It removes the recorded certificate from the
trusted roots (thumbprint and subject checked) and crosses it off the list; when that fails, it stays on the list
for the next run of setup or of the uninstaller. Then it deletes the Start menu shortcut (when it points into the
program folder). Then it deletes the files in the renamed folder but the running `Uninstall.exe` and its `.config`,
and tries to delete leftover `.new` and `.old` folders (the next setup removes what is left of them). For what is
left of the renamed folder, the uninstaller asks Windows to delete it at the next restart. It also starts a hidden
command prompt from System32, with a clean environment, that tries once a second for up to 10 minutes to delete the
folder; that works once the uninstaller has ended. Both are needed: the command prompt mostly deletes the folder
within seconds, but it ends after 10 minutes and when the user signs out, while the uninstaller window may stay
open longer. Until the restart, Windows keeps the paths in `PendingFileRenameOperations`
(`HKLM\SYSTEM\CurrentControlSet\Control\Session Manager`), and another program's setup may take that for a restart
that is still due. Only the renamed folder is deleted this way, a name that nothing installed later can have. A
renamed folder that is still there is also deleted by the next setup. The uninstaller is never copied to `%TEMP%`.
Afterwards the part with the user's rights removes this user's start-up entry and desktop shortcut (only the
keyboard's own), leftovers of version 0.1, and the user's settings if that was chosen. Other users' start-up
entries and settings stay where they are. While the window of an uninstaller that has finished is still open, a new
setup in the same session ends with 1618: "Setup or the uninstaller of the On-Screen Keyboard is already running."
(the uninstaller holds the session lock until its window is closed). Such a window in another user's session does
not stop setup: its program file is gone from the program folder. But once the keyboard is installed again, Windows
names that path for the window again, and setup ends with 1603 until that user closes it: "The uninstaller window
is open for another user of this PC (Uninstall.exe in session <n>). That user needs to close it or sign out first,
then try again."

**Exit codes:** setup and the uninstaller return 0 (done), 1602 (cancelled, or the administrator prompt answered
with No), 1603 (failed; also an invalid command line, a start from the network, and a start as administrator under
another account than the one signed in on this screen, as the system account (SYSTEM), or in a session without a
Windows desktop) and 1618 (setup or the uninstaller runs already in this session, or another one does its
machine-wide steps). The administrator part returns 0, 2 (still running), 3 (signature check failed), 1603 or 1618;
setup turns 2 and 3 into 1603 with a message and passes 1618 on. Setup's log is
`%TEMP%\OnScreenKeyboard-Setup.log`; it includes the lines the administrator part sent. It is written only as a
plain file: when that name is a link (a symbolic link or another reparse point, or a file with more than one name),
its lines are dropped.

## The start-up log

`%APPDATA%\OnScreenKeyboard\startup.log`, one line per start of the keyboard, newest last, the last 200 kept.
Test mode writes nothing. A line looks like this (from the unit tests):

```
2026-12-14 09:05:07  started | policy=Start build=signed version=0.2.0 pid=4242 uiaccess=yes integrity=high(0x3000) elevation=Limited user=S-1-5-21-... session=1 desktop=WinSta0\Default exe="C:\Program Files\OnScreenKeyboard\OnScreenKeyboard.exe" ignored=none variables=none
```

It holds names only: never anything typed, never the value of an argument or a variable. `ignored` lists the
arguments the signed build did not act on, `variables` the .NET runtime variables that were set (marked
`(loads code)` where they make the runtime load other code). The profiler names of the .NET Framework
(`COR_ENABLE_PROFILING`, `COR_PROFILER`, `COR_PROFILER_PATH` and its 32 and 64 forms), the crash dump names and
`DOTNET_EnableDiagnostics` are listed but never marked: .NET does not read the first, and the others load no code.
`policy` is what the start-up rules decided; the signed build carries it out, the development build only writes
it down:

| policy | When | The signed build |
|---|---|---|
| `Start` | everything as expected | starts |
| `EndAccount` | SYSTEM, LocalService, NetworkService, or the account cannot be read | ends at once, without a log line |
| `EndDesktop` | not on `WinSta0\Default`, or in session 0 | ends |
| `EndRuntimeVariable` | a .NET profiler is switched on (`CORECLR_ENABLE_PROFILING` or `CORECLR_ENABLE_NOTIFICATION_PROFILERS` set to anything but zero), or a start-up hook, another garbage collector, another ICU library (`DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU`) or a diagnostics port is named | shows a message, ends |
| `RestartUnelevated` | it was started as administrator | asks Explorer to start it again, unelevated, and ends |
| `EndElevated` | started as administrator, and Explorer runs elevated too, or not at all | shows a message, ends |

The rules run in `Main`, after the .NET runtime has started. For the runtime variables that is too late to keep
their code out: the runtime loads a profiler or another garbage collector, and connects to a diagnostics port,
before `Main`, and it loads an ICU library the first time text is sorted, cased or formatted, which can be before
`Main` too. So `EndRuntimeVariable` is a notice that something is wrong, not a barrier (see Risks that remain).

`uiaccess=no` in a line with `build=signed` is not expected: when a condition fails, Windows normally refuses to
start the signed copy at all (see above). Should it happen, the keyboard runs, but it cannot type into windows
that run as administrator, and its toolbar warns when you try.

## How to check an installation

- **The start-up log:** `Get-Content "$env:APPDATA\OnScreenKeyboard\startup.log" -Tail 3`. The last line should
  say `build=signed`, `uiaccess=yes`, `integrity=high(0x3000)` for an administrator (`medium(0x2010)` for a
  standard user), `elevation=Limited` (or `Default`), `desktop=WinSta0\Default`, `variables=none`.
- **The signatures:** `Get-AuthenticodeSignature "C:\Program Files\OnScreenKeyboard\OnScreenKeyboard.exe"`, and
  the same for `Uninstall.exe`. After installation: `Valid`, signer `CN=On-Screen Keyboard (self-signed on this
  PC)`. On the build PC, or anywhere the certificate is not trusted: `UnknownError`, "A certificate chain
  processed, but terminated in a root certificate which is not trusted by the trust provider", which is expected
  there.
- **The trusted certificate:** its thumbprint is in the entry,
  `(Get-ItemProperty HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OnScreenKeyboard).CertificateThumbprint`,
  and it must equal `(Get-AuthenticodeSignature "C:\Program Files\OnScreenKeyboard\OnScreenKeyboard.exe").SignerCertificate.Thumbprint`.
  `certutil -store Root <thumbprint>` shows the certificate in the PC's trusted roots (reading needs no
  administrator rights). After the removal, or after an update for the old thumbprint, it reports
  "Object was not found". The value `PendingCertificateThumbprints` in the same key is normally not there; when it
  is, it names certificates that the next run of setup or of the uninstaller removes (see the pending list above).
- **After the removal:** `Get-ChildItem "C:\Program Files" -Filter "OnScreenKeyboard.removing-*"` finds nothing
  once the uninstaller window is closed: some seconds later, or at the latest after the next restart. Until that
  restart, `(Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager").PendingFileRenameOperations`
  lists the paths of that folder; Windows skips what is gone already.
- **The keyboard does not start at all** from the Start menu, with the message "A referral was returned from the
  server" (error 8235): Windows refused UI access, because the certificate is not in `LocalMachine\Root` or a
  program file was changed. Running setup again repairs it.
- **The diagnostics channel:** while the keyboard runs,
  `Get-ChildItem \\.\pipe\ | Where-Object Name -eq "dotnet-diagnostic-<pid>"` lists the .NET runtime's
  diagnostics pipe of the keyboard; `<pid>` is the keyboard's process id (`pid=` in the last line of the start-up
  log). The command only reads. Expect the pipe to be there: the standard .NET host cannot switch it off (see
  Risks that remain).
- **Typing:** open PowerShell with "Run as administrator", tap into it and type. The automated version is
  `tools/TouchTest`, in two checks after installation: `--installed --tests admin`, elevated, types a word into an
  elevated console of its own and passes when the word arrives; `--installed --tests uipi`, in a normal console,
  taps the same keys over a window of its own and passes when nothing arrives within 3 s. Steps:
  1. Publish TouchTest self-contained, in a normal console:
     `dotnet publish tools\TouchTest\TouchTest.csproj -c Release -r win-x64 --self-contained -o <folder>`
     (on an Arm PC `-r win-arm64`). That TouchTest brings its own .NET host and runtime (about 160 MB) and loads
     them from its own folder. Only this TouchTest can do the real admin check. A framework-dependent publish
     (without `--self-contained`) and the output of `dotnet build` take .NET files and settings from folders and
     variables that the user's normal programs can change, so a real admin run stops at once when its .NET runtime
     does not come from its own folder (a dry run only reports it). Then, in a console opened with "Run as
     administrator", copy that whole folder into a new folder under `C:\Program Files` (for example
     `C:\Program Files\TouchTest`), and run the admin check from there: an elevated program loads its files from
     its own folder, so that folder must be one that only administrators can change. A real admin run stops
     otherwise (a dry run only reports it): the folder must be on a local fixed NTFS or ReFS drive, must not be or
     lie below a link, and it and everything in it must belong to Administrators, SYSTEM or TrustedInstaller and
     let no other account change it. Use the 64-bit build: a 32-bit TouchTest on 64-bit Windows stops.

     A real admin run also stops at once (a dry run only reports it) when one of these environment variables is
     set, because with them .NET loads other code or writes a file: `DOTNET_ROOT*`, `DOTNET_ADDITIONAL_DEPS`,
     `DOTNET_SHARED_STORE`, `COREHOST_TRACE*`, `DOTNET_HOST_TRACE*`, `DOTNET_EnableEventPipe`,
     `DOTNET_EventPipeOutputPath`, `DOTNET_EventPipeConfig` and `DOTNET_JitStdOutFile` (these four also with
     `COMPlus_` in front), and the profiler, start-up hook, GC and other runtime variables that the keyboard
     refuses. It also stops when `ProgramFiles`, `ProgramFiles(x86)` or `ProgramW6432` does not name the folder
     that Windows has for it. That stop is only a notice: the .NET host and runtime read these variables before
     TouchTest's own code runs, so what they name has already been loaded or written (see Risks that remain).
     Remove the variable (System Properties, Environment Variables; Windows sets the Program Files variables
     itself), open a new console with "Run as administrator" and start again. Or check by hand instead: type a few
     letters into an administrator PowerShell with the keyboard.
  2. Choose one keys file for both checks, in a folder that does not exist yet, for example
     `C:\Users\Public\TouchTest\keys.json`, and give it to both as `--keys-file <full path>`. The real admin check
     and every uipi check need it; only the admin dry run can do without it (it then writes no keys file). The path
     must start with the letter of a local fixed drive, such as `C:\`. Anything else is refused with exit code 100,
     before anything is made or written: a relative path (an elevated console starts in `C:\Windows\System32`, so
     it would name another file in each console), a `\\server\share` path, a path that starts with `\\?\`, `\\.\`
     or `\??\`, a path with a stream name (`keys.json:x`), and a path on a mapped network drive, a removable drive
     or a drive letter that does not exist. A file on a subst drive is refused when it is opened, and so is a file
     reached through a link. An existing file is replaced only when it is a TouchTest keys file. The installed
     admin check makes the file, and its folder if that is missing, owned by Administrators: only Administrators
     and SYSTEM may change them, and the desktop's user may read them (every user, when the admin check cannot read
     the desktop's account). A folder that is there already keeps its permissions, so delete a
     `C:\Users\Public\TouchTest` folder of earlier runs first: in `C:\Users\Public` every signed-in user may delete
     or add files in such a folder. The uipi check stops (a dry run only reports it) when the keys file is not
     owned by Administrators or another account may change it, because whoever can change the file chooses where
     the taps go. When the elevated console runs as another account (a standard user typed an administrator's
     password), choose a folder both accounts can open, such as `C:\Users\Public\TouchTest`; the admin check says
     so when it notices.
  3. Open the keyboard. Then do the dry runs: in the elevated console
     `TouchTest --installed --tests admin --dry-run --keys-file <full path>`, then in a normal console
     `TouchTest --installed --tests uipi --dry-run --keys-file <the same full path>`. A dry run taps nothing and
     opens no window. TouchTest never shows the keyboard: both checks, dry run or not, stop when it is hidden.
  4. The real runs: the same two commands without `--dry-run`, the uipi check within 30 minutes of the admin check
     and without using the keyboard in between. Leave the keyboard open in between: TouchTest never shows it.
     Nobody may use the mouse, keyboard or screen meanwhile: TouchTest waits until nobody has used them for 2 s
     before it opens its console or window and again before the first tap. It stops when a modifier key (Ctrl, Alt,
     Shift, Windows) is down before a tap, and a modifier key still down after the last tap means the check does
     not pass.

  The admin check's console ("TouchTest admin target - do not touch") is `conhost.exe` with Windows PowerShell
  from System32, running a fixed script with a minimal environment; the admin dry run prints its command line and
  environment. It sends the typed line back through a pipe that only Administrators and SYSTEM may open, ends after
  120 s at the latest, and is closed with TouchTest, however TouchTest ends. Before the first tap the admin check
  makes sure that enough of these 120 s are left for the taps and the answer (1 s per tap and 15 s more); otherwise
  it stops without tapping. That happens when it had to wait long for nobody to use the PC. TouchTest shows text
  that arrived only when it is the word it typed (or, in the uipi check, made of its letters); other text is
  reported by its length only. A modifier key still down at the end is released (with a warning) only when
  TouchTest injected something; otherwise it is someone's own and is left alone.

## Testing without installing

Never run setup or the uninstaller on a development PC without `/test-root <folder>` unless you mean to install.
With it, everything goes below that folder (`Program Files\OnScreenKeyboard`, `Common Start Menu`, `Start Menu`,
`Desktop`, `AppData`, `Programs\OnScreenKeyboard` for version 0.1), the registry values go to `machine.txt` and
`user.txt` there, the trusted roots are only written down in `machine.txt`, the signatures of the program files
are not checked, nothing asks for administrator rights (both parts run in one process), and the keyboard is never
started (the log says how it would have been). The certificate itself is checked as in a real install. A
relative folder counts from the folder setup was started in. A test run uses a machine-wide lock of its own
(`Global\OnScreenKeyboard.Setup.Machine.Test`), does not check the Start menu folder or the account setup runs as,
never asks Windows to delete anything at the next restart (what the uninstaller would leave to Windows is only
written down in `machine.txt`, under the key
`SYSTEM\CurrentControlSet\Control\Session Manager\PendingFileRenameOperations`, one value per path, named 0001,
0002 and so on in the order Windows would delete them), and does not ask a running keyboard to close (it only waits
for it to end).

- `-p:UnsignedPayload=true` builds setup without signing (file name ending in `-unsigned`);
  `-p:PrebuiltApp=<folder>` copies an already published keyboard instead of publishing it, and only together
  with `-p:UnsignedPayload=true` (otherwise the build stops: "PrebuiltApp is only for unsigned test builds: add
  -p:UnsignedPayload=true."). Build the x64 and the arm64 setup one after the other, never at the same time: they
  share the obj and output folders.
- `TouchTest --installed --tests admin --dry-run --app <development build> --keys-file <full path>` starts a
  development build in test mode and checks that UI Automation finds the keys where the state dump says;
  `TouchTest --installed --tests uipi --dry-run --app <the same build> --keys-file <the same full path>` does the
  same from the keys file. Neither needs elevation, and nothing is tapped. The keys file of these runs gets the
  permissions of its folder, and the uipi dry run with `--app` does not check them. Run from the output of
  `dotnet build`, the admin dry run also says that a real run would stop, because this TouchTest is not the
  self-contained publish; for a development build that is expected.

Only a real installation can show: typing into an elevated window, whether the uipi check's taps are blocked,
the message filters at High integrity, hiding on lock and showing on unlock, the restart through Explorer when
the keyboard is started as administrator, the administrator prompt itself, and the trust in `LocalMachine\Root`
with WinVerifyTrust then returning 0.

## Risks that remain

- **Runtime variables load code before the keyboard can refuse.** The .NET runtime reads its profiler
  (`CORECLR_ENABLE_PROFILING`, `CORECLR_PROFILER_PATH` and others), garbage collector (`DOTNET_GCName`,
  `DOTNET_GCPath`) and diagnostics port (`DOTNET_DiagnosticPorts`) variables while it starts, before `Main`, and it
  loads the ICU library that `DOTNET_SYSTEM_GLOBALIZATION_APPLOCALICU` names the first time text is sorted, cased
  or formatted (when it cannot load it, the runtime ends the program at once). A program that already runs under
  the user's account can set them, for example in `HKCU\Environment`, which Explorer passes on to the programs it
  starts (at once after a settings broadcast, and at every sign-in). The keyboard checks for them in `Main`, after
  the runtime has started: it sees them, says why and ends, but by then the DLL they name may have been loaded into
  its process, which has UI access, and that DLL can drive the windows that run as administrator on this desktop.
  So the check is a notice, not a barrier. Start-up hooks are not affected (switched off). Closing this gap would
  take a native host of our own as the signed `OnScreenKeyboard.exe`, one that removes these variables from its own
  environment before it loads the runtime; the project uses the standard .NET host.
- **The runtime's diagnostics channel.** While the keyboard runs, the .NET runtime in it takes commands from
  diagnostics tools on a named pipe, `\\.\pipe\dotnet-diagnostic-<pid>`. Programs that run as the same user can
  send them, and one of them attaches a profiler, which loads a DLL into the keyboard's process, with its UI
  access. The channel can only be switched off when the runtime starts, with `DOTNET_EnableDiagnostics=0` (or
  `DOTNET_EnableDiagnostics_IPC=0`) in the keyboard's own environment, and setting that takes a small native host
  of our own instead of the standard .NET host (as above). For an administrator with the default UAC setting this
  adds a route of a kind that already exists: Microsoft does not treat UAC as a security boundary (see below). For
  a standard user, code loaded this way could use the keyboard's UI access as described there. How to list the
  pipe: How to check an installation, above.
- **Setup's administrator part and the elevated TouchTest read variables from the user's environment too.** The
  administrator part of setup and of the uninstaller is a .NET Framework program, which loads a profiler that its
  variables (`COR_ENABLE_PROFILING`, `COR_PROFILER`, `COR_PROFILER_PATH`) name, and it does not check them. The
  TouchTest admin check is an elevated .NET program, started from an environment that the user's normal programs
  can change (`HKCU\Environment`). So it must be the self-contained publish of TouchTest (How to check an
  installation, step 1). A framework-dependent publish or the output of `dotnet build` takes .NET files and
  settings from folders and variables that the user's normal programs can change, and a real admin run with one of
  them stops. The self-contained TouchTest still reads some variables before its own code runs: with some of them
  .NET loads other code, with others it writes a file with administrator rights. A real admin run stops when one
  of these is set: `DOTNET_ROOT*`, `DOTNET_ADDITIONAL_DEPS`, `DOTNET_SHARED_STORE`, `COREHOST_TRACE*`,
  `DOTNET_HOST_TRACE*`, `DOTNET_EnableEventPipe`, `DOTNET_EventPipeOutputPath`, `DOTNET_EventPipeConfig` and
  `DOTNET_JitStdOutFile` (these four also with `COMPlus_` in front), and the profiler, GC and other runtime
  variables above (start-up hooks are switched off). It also stops when `ProgramFiles`, `ProgramFiles(x86)` or
  `ProgramW6432` does not name the folder that Windows has for it. That stop is only a notice: what these variables
  name has been loaded or written by then, and .NET reads more variables than these. Instead of TouchTest you can
  check by hand: type a few letters into an administrator PowerShell with the keyboard. So for an administrator
  under UAC, a program of that user can make these elevated programs load its code: a route of the same kind as
  the two above, not a new kind (see UAC below). When a standard user typed an administrator's password, these
  processes get that administrator's environment instead, which the standard user's programs cannot change.
- **UAC is not a security boundary.** For an administrator the keyboard runs at High integrity with UI access.
  Microsoft does not treat the line between an administrator's normal and elevated programs as a security
  boundary, and a program of that user has other ways to reach administrator rights. The keyboard adds as little
  as it can (signed, fixed place, `--hidden` only, odd starts refused, no `Exit` message from normal programs),
  but it does not make an administrator's desktop a protected place. For a standard user the keyboard can type
  into elevated windows that an administrator opened on that user's desktop, which is the feature, and which code
  in the keyboard's process (see above) could use as well.
- **No input on the secure desktop.** The UAC prompt (when it dims the screen) and the sign-in screen run on the
  secure desktop, where no program can type, UI access or not. Users need Windows' own on-screen or touch
  keyboard there. The keyboard also hides while the session is locked, so that it never shows suggestions or
  learned words over the lock screen.
- **Setup is the root of trust.** Setup is not signed, and it tells Windows to trust the certificate it carries.
  Its checks of the certificate and the signatures catch a damaged file, not a deliberately changed setup, which
  could carry a certificate and signatures of its own. Only run a setup you built yourself or got from someone
  you trust, from a folder that only you can change. The copy its administrator part starts from lies in a new
  folder in the user's own temp folder: other users cannot change it, but the user's own programs can, just as
  they can change setup in the folder it was started from.
- **The private key existed for a few seconds** on the build PC. The key store does not export it, and it was
  deleted from the store and from the disk, but while it existed any program of the build user could sign with
  it, or copy its key file, which the user's own DPAPI keys unlock, and sign with it later. Every PC that installs
  that release would trust whatever was signed that way, as code signed by the keyboard's certificate, until the
  release is updated or removed. Build releases on a PC you trust.
- **A signed build that is stopped, or whose delete fails, can leave the key behind.** A build that is cancelled or
  killed while the one-time certificate exists (or a ReleaseSigner run that gets a second Ctrl+C), or a run whose
  delete of them fails (ReleaseSigner then says so, and the build fails), can leave the certificate in
  `Cert:\CurrentUser\My` and its private key in the build user's key store. They stay there, usable as above, until
  the next signed build removes them, before it makes a new one.
  `Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq "CN=On-Screen Keyboard (self-signed on this PC)"`
  lists a certificate that was left.
- **The program folder's permissions** protect everything but the two signed program files: the keyboard's
  unsigned DLLs and the runtime run with UI access too, and setup checks only the two program files. Only
  administrators can change `C:\Program Files`; never change that.
- **Files the user's programs can change.** The keyboard reads its settings and learned words from `%APPDATA%`,
  which every program of the user can write. They are read as data, but a bug in reading them would run in a
  process with UI access.
- **Crash reports.** Without `createdump.exe` the runtime writes no dump, but Windows Error Reporting may still
  collect one if the keyboard crashes, depending on how the PC is set up.
- **Other users' start-up entries** (when they switched "Start with Windows" on in the keyboard's settings) stay
  behind after the removal and point to a program that is gone; setup's administrator part never touches other
  users' settings.
