; Windows dock 安装包（Inno Setup 7）
;
; 每用户安装（PrivilegesRequired=lowest）：
;   · 默认装到 %LOCALAPPDATA%\Programs\WindowsDock（目录与 EXE 用无空格的标识名），不需要管理员权限、不弹 UAC；
;     界面、快捷方式与卸载列表里的显示名统一用 {#AppName}（Windows dock）。
;   · 应用数据用默认的 %APPDATA%\WindowsDock（不写机器级 WINDOWSDOCK_HOME）；
;   · 内建自动更新下载安装包后静默运行本安装器（/SILENT /RELAUNCH=1），
;     安装完成由 [Run] 的 RelaunchAfterUpdate 重新拉起 Windows dock。
; 仍然是「自包含发布」（payload 里带 coreclr/hostfxr），目标机不需要预装 .NET 10、不需要 DOTNET_ROOT。

#define AppName "Windows dock"
#define AppDirName "WindowsDock"
#ifndef AppVersion
  #define AppVersion "2.1.3"
#endif
#define AppPublisher "sujiu0616-art"
#define AppExe "WindowsDock.exe"

[Setup]
AppId={{5FA548CE-9FE7-445C-A44C-712874D1EF9F}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\{#AppDirName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
AlwaysUsePersonalGroup=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=WindowsDock-Setup-{#AppVersion}
SetupIconFile=payload\WindowsDock.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
LicenseFile=license.rtf
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes

[Languages]
Name: "chs"; MessagesFile: "compiler:Default.isl"

[Tasks]
; 桌面图标不放进可选任务：静默安装时任务默认不勾，桌面就会留着上一次（vbs 时代）的旧图标。
; 自启给成安装选项（默认勾选）：勾了就写好 HKCU Run 键 + 登录计划任务，
; 用户不需要自己碰注册表，也不需要额外跑什么命令（2026-11-30 用户要求）。
Name: "autostart"; Description: "开机时自动启动 {#AppName}"; GroupDescription: "启动选项："; Flags: checkedonce

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"

[Registry]
; 开机自启不在这里写：统一由 CurStepChanged 调用 `WindowsDock.exe --set-autostart on|off|keep`
; 处理（同时维护 HKCU Run 键、登录计划任务和 StartupApproved 禁用位）。
; 交互安装按「开机时自动启动」任务选项；静默更新传 keep，保留用户当前设置。

; 资源管理器右键“添加到拓展坞”（vbs 时代靠 add-to-dock.vbs，现在自包含版可以直接调 exe）
Root: HKCU; Subkey: "Software\Classes\*\shell\WindowsDockAdd"; ValueType: string; ValueName: ""; \
    ValueData: "添加到拓展坞"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\WindowsDockAdd"; ValueType: string; ValueName: "Icon"; \
    ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\*\shell\WindowsDockAdd\command"; ValueType: string; ValueName: ""; \
    ValueData: """{app}\{#AppExe}"" --add-to-dock ""%1"""
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WindowsDockAdd"; ValueType: string; ValueName: ""; \
    ValueData: "添加到拓展坞"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WindowsDockAdd"; ValueType: string; ValueName: "Icon"; \
    ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WindowsDockAdd\command"; ValueType: string; ValueName: ""; \
    ValueData: """{app}\{#AppExe}"" --add-to-dock ""%1"""

; 资源管理器右键“添加到启动台”（写入 LaunchpadItems；启动台里已经有的会自动跳过）
Root: HKCU; Subkey: "Software\Classes\*\shell\WindowsDockAddLaunchpad"; ValueType: string; ValueName: ""; \
    ValueData: "添加到启动台"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\WindowsDockAddLaunchpad"; ValueType: string; ValueName: "Icon"; \
    ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\*\shell\WindowsDockAddLaunchpad\command"; ValueType: string; ValueName: ""; \
    ValueData: """{app}\{#AppExe}"" --add-to-launchpad ""%1"""
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WindowsDockAddLaunchpad"; ValueType: string; ValueName: ""; \
    ValueData: "添加到启动台"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WindowsDockAddLaunchpad"; ValueType: string; ValueName: "Icon"; \
    ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WindowsDockAddLaunchpad\command"; ValueType: string; ValueName: ""; \
    ValueData: """{app}\{#AppExe}"" --add-to-launchpad ""%1"""

[Run]
Filename: "{app}\{#AppExe}"; Description: "立即启动 {#AppName}"; Flags: nowait postinstall skipifsilent
; 自动更新：安装器静默跑完后把 Windows dock 重新拉起来（仅 /RELAUNCH=1 时执行）
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Flags: nowait; Check: RelaunchAfterUpdate

[UninstallRun]
; --uninstall 关闭 Dock、清自启项、删登录计划任务，不碰原生任务栏。
Filename: "{app}\{#AppExe}"; Parameters: "--uninstall"; Flags: runhidden; RunOnceId: "WindowsDockUninstall"

[Code]
// ── 旧版 MacDock 免卸载自动迁移（仅安装器使用，C# 应用源码保持不含旧名） ──────────
// 触发条件与边界：
//   · 数据迁移只在「新数据目录还没有 config.json，且旧目录有 config.json」时执行，
//     绝不覆盖已有 2.x 配置；旧目录 %APPDATA%\MacDock 完整保留作备份。
//   · 旧程序退场（静默跑旧官方卸载器，失败则降级摘牌）只在检测到真实旧安装或旧自启时执行，
//     避免仅残留旧备份数据就把自定义安装目录强行改回默认目录。
//   · 必须放在 PrepareToInstall（静默安装与在线更新同样会执行），不能放 NextButtonClick。

const
  LegacyUninstallSubKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6D1B7A52-3C4E-4F8B-9E27-5A6C1D0B7F31}_is1';
  LegacyRunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  LegacyApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  LegacyRunOnceKey = 'Software\Microsoft\Windows\CurrentVersion\RunOnce';

var
  LegacyProgramDetected: Boolean;
  LegacyInstallDir: String;
  LegacyUninstallString: String;

function FindWindowW(lpClassName, lpWindowName: String): LongWord; external 'FindWindowW@user32.dll stdcall';
function PostMessageW(hWnd, Msg, wParam, lParam: LongWord): LongBool; external 'PostMessageW@user32.dll stdcall';


function TrimDirSlash(const S: String): String;
begin
  Result := Trim(S);
  while (Length(Result) > 3) and ((Result[Length(Result)] = '\') or (Result[Length(Result)] = '/')) do
    Delete(Result, Length(Result), 1);
end;

function UnquotePath(const S: String): String;
var
  P: Integer;
begin
  Result := Trim(S);
  P := Pos('.exe', Lowercase(Result));
  if P > 0 then
    Result := Copy(Result, 1, P + 3);
  Result := RemoveQuotes(Trim(Result));
end;

procedure QueryLegacyState();
var
  RunVal: String;
begin
  LegacyUninstallString := '';
  LegacyInstallDir := '';
  RegQueryStringValue(HKCU, LegacyUninstallSubKey, 'UninstallString', LegacyUninstallString);
  if not RegQueryStringValue(HKCU, LegacyUninstallSubKey, 'InstallLocation', LegacyInstallDir) then
    LegacyInstallDir := '';
  LegacyInstallDir := TrimDirSlash(LegacyInstallDir);
  if (LegacyInstallDir = '') and (LegacyUninstallString <> '') then
    LegacyInstallDir := TrimDirSlash(ExtractFilePath(UnquotePath(LegacyUninstallString)));

  RunVal := '';
  RegQueryStringValue(HKCU, LegacyRunKey, 'MacDock', RunVal);

  LegacyProgramDetected :=
    RegKeyExists(HKCU, LegacyUninstallSubKey) or
    (RunVal <> '') or
    FileExists(ExpandConstant('{localappdata}\Programs\MacDock\MacDock.exe')) or
    ((LegacyInstallDir <> '') and FileExists(AddBackslash(LegacyInstallDir) + 'MacDock.exe'));
end;

function JsonEscapeBackslashes(const S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '\', '\\', True);
end;

function ToForwardSlashes(const S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '\', '/', True);
end;

function CopyDirTree(const SrcDir, DstDir: String): Boolean;
var
  FindRec: TFindRec;
  SrcPath, DstPath: String;
begin
  Result := True;
  if not ForceDirectories(DstDir) then
  begin
    Result := False;
    exit;
  end;
  if FindFirst(AddBackslash(SrcDir) + '*', FindRec) then
  try
    repeat
      if (FindRec.Name <> '.') and (FindRec.Name <> '..') and
         ((FindRec.Attributes and $400) = 0) then // 跳过符号链接/联接点，避免跨目录递归
      begin
        SrcPath := AddBackslash(SrcDir) + FindRec.Name;
        DstPath := AddBackslash(DstDir) + FindRec.Name;
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          Result := CopyDirTree(SrcPath, DstPath) and Result
        else if not CopyFile(SrcPath, DstPath, False) then
          Result := False;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

procedure MigrateLegacyUserData(const SrcDir, DstDir: String);
var
  CfgSrc, CfgDst, Txt, OldClean, NewClean: String;
  Raw: AnsiString;
begin
  OldClean := TrimDirSlash(SrcDir);
  NewClean := TrimDirSlash(DstDir);
  CfgSrc := AddBackslash(OldClean) + 'config.json';
  CfgDst := AddBackslash(NewClean) + 'config.json';

  if FileExists(CfgDst) then
  begin
    Log('Legacy data migration skipped: target config.json already exists');
    exit;
  end;
  if not FileExists(CfgSrc) then
    exit;

  try
    if not ForceDirectories(NewClean) then
    begin
      Log('Legacy data migration failed: cannot create target data folder');
      exit;
    end;
    if not CopyFile(CfgSrc, CfgDst, False) then
    begin
      Log('Legacy data migration failed: cannot copy config.json');
      exit;
    end;

    // 常用应用频次与图标缓存一并带过来，建议段「常用优先」和首次打开速度不受影响；
    // 启动台扫描缓存与旧日志故意不带，让新版按新分类规则重新扫描。
    if FileExists(AddBackslash(OldClean) + 'launch-stats.json') then
      CopyFile(AddBackslash(OldClean) + 'launch-stats.json', AddBackslash(NewClean) + 'launch-stats.json', False);
    if DirExists(AddBackslash(OldClean) + 'web-icons') then
      CopyDirTree(AddBackslash(OldClean) + 'web-icons', AddBackslash(NewClean) + 'web-icons');
    if DirExists(AddBackslash(OldClean) + 'icon-cache') then
      CopyDirTree(AddBackslash(OldClean) + 'icon-cache', AddBackslash(NewClean) + 'icon-cache');
    if FileExists(AddBackslash(OldClean) + 'notify-icon.png') then
      CopyFile(AddBackslash(OldClean) + 'notify-icon.png', AddBackslash(NewClean) + 'notify-icon.png', False);

    // 改写 config.json 里指向旧数据目录的绝对路径（JSON 转义双反斜杠、单反斜杠、正斜杠三种形态）。
    // LoadStringFromFile / SaveStringToFile 往返 UTF-8 且无 BOM，已实测中文路径不乱码。
    if LoadStringFromFile(CfgDst, Raw) then
    begin
      Txt := String(Raw);
      StringChangeEx(Txt, JsonEscapeBackslashes(OldClean), JsonEscapeBackslashes(NewClean), False);
      StringChangeEx(Txt, OldClean, NewClean, False);
      StringChangeEx(Txt, ToForwardSlashes(OldClean), ToForwardSlashes(NewClean), False);
      SaveStringToFile(CfgDst, Txt, False);
    end;

    Log('Legacy data migration done: ' + CfgSrc + ' -> ' + CfgDst);
  except
    Log('Legacy data migration exception: ' + GetExceptionMessage);
  end;
end;

procedure DeleteLegacyTask(const TaskName: String);
var
  Svc, Folder: Variant;
begin
  try
    Svc := CreateOleObject('Schedule.Service');
    Svc.Connect();
    Folder := Svc.GetFolder('\');
    Folder.DeleteTask(TaskName, 0);
    Log('Legacy scheduled task removed: ' + TaskName);
  except
    Log('Legacy scheduled task cleanup skipped/failed: ' + TaskName);
  end;
end;

procedure CleanupLegacyAutostartAndShortcuts();
begin
  // 只动旧名（MacDock / MacDockWarmup / WinDock），绝不碰新版 WindowsDock 自启项。
  RegDeleteValue(HKCU, LegacyRunKey, 'MacDock');
  RegDeleteValue(HKCU, LegacyApprovedKey, 'MacDock');
  RegDeleteValue(HKCU, LegacyRunOnceKey, 'MacDockRestoreTaskbar');
  DeleteLegacyTask('MacDock');
  DeleteLegacyTask('MacDockWarmup');

  DeleteFile(ExpandConstant('{userdesktop}\MacDock.lnk'));
  DeleteFile(ExpandConstant('{commondesktop}\MacDock.lnk'));
  DeleteFile(ExpandConstant('{userprograms}\MacDock\MacDock.lnk'));
  DeleteFile(ExpandConstant('{commonprograms}\MacDock\MacDock.lnk'));
  DeleteFile(ExpandConstant('{userprograms}\MacDock\新建文件.lnk'));
  DeleteFile(ExpandConstant('{commonprograms}\MacDock\新建文件.lnk'));
  DeleteFile(ExpandConstant('{userprograms}\MacDock\Uninstall MacDock.lnk'));
  DeleteFile(ExpandConstant('{commonprograms}\MacDock\Uninstall MacDock.lnk'));
  // 仅在文件夹已空时移除，避免误删用户自己放进该目录的其他快捷方式。
  RemoveDir(ExpandConstant('{userprograms}\MacDock'));
  RemoveDir(ExpandConstant('{commonprograms}\MacDock'));
  DeleteFile(ExpandConstant('{localappdata}\Microsoft\Windows\WinX\Group3\MacDock 新建文件.lnk'));

  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\MacDockAdd');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\MacDockAdd');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\MacDockAddLaunchpad');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\MacDockAddLaunchpad');
end;

procedure AskOldMacDockToQuit(const ExeDir: String);
var
  OldExe: String;
  ResultCode: Integer;
begin
  OldExe := AddBackslash(ExeDir) + 'MacDock.exe';
  try
    if FileExists(OldExe) then
      Exec(OldExe, '--quit', ExeDir, SW_HIDE, ewWaitUntilTerminated, ResultCode)
    else
      // 窗口标题旧版为 MacDock：补发一次 WM_CLOSE（16）让窗口正常关闭。
      PostMessageW(FindWindowW('', 'MacDock'), 16, 0, 0);
  except
    Log('Legacy --quit request exception: ' + GetExceptionMessage);
  end;
end;

function RunLegacyOfficialUninstaller(): Boolean;
var
  Candidates: array[0..2] of String;
  UninstExe, WorkDir: String;
  ResultCode, I, WaitSteps: Integer;
  ExecOk: Boolean;
begin
  Result := False;
  Candidates[0] := UnquotePath(LegacyUninstallString);
  Candidates[1] := AddBackslash(LegacyInstallDir) + 'unins000.exe';
  Candidates[2] := ExpandConstant('{localappdata}\Programs\MacDock\unins000.exe');

  UninstExe := '';
  for I := 0 to 2 do
    if (Candidates[I] <> '') and FileExists(Candidates[I]) then
    begin
      UninstExe := Candidates[I];
      break;
    end;

  if UninstExe = '' then
  begin
    Log('Legacy official uninstaller not found; using fallback retirement');
    exit;
  end;

  WorkDir := ExtractFilePath(UninstExe);
  AskOldMacDockToQuit(WorkDir);
  ExecOk := False;
  ResultCode := -1;
  try
    ExecOk := Exec(UninstExe, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', WorkDir, SW_HIDE, ewWaitUntilTerminated, ResultCode);
  except
    Log('Legacy uninstaller exec exception: ' + GetExceptionMessage);
  end;
  Log('Legacy uninstaller exec: ok=' + IntToStr(Ord(ExecOk)) + ' exit=' + IntToStr(ResultCode));

  // Inno 卸载器会派生临时副本后让父进程先退出；以卸载键消失作为真正收尾完成的信号。
  // 新安装目录已强制指向 WindowsDock（与旧目录不同），即使残余临时副本还在清旧目录也不冲突。
  WaitSteps := 0;
  while (WaitSteps < 120) and (RegKeyExists(HKCU, LegacyUninstallSubKey) or FileExists(UninstExe)) do
  begin
    Sleep(500);
    Inc(WaitSteps);
    if (not RegKeyExists(HKCU, LegacyUninstallSubKey)) and (WaitSteps > 10) then
      break;
  end;

  Result := not RegKeyExists(HKCU, LegacyUninstallSubKey);
  if Result then
    Log('Legacy official uninstaller completed cleanly')
  else
    Log('Legacy official uninstaller did not fully complete; running fallback retirement');
end;

procedure FallbackRetireLegacyInstall();
begin
  // 降级「摘牌停用」：关掉旧进程、清自启与快捷方式、移除右键菜单与旧卸载条目。
  // 旧目录里的残留文件不再被启动，也不会与新版同时运行。
  AskOldMacDockToQuit(LegacyInstallDir);
  CleanupLegacyAutostartAndShortcuts();
  if RegKeyExists(HKCU, LegacyUninstallSubKey) then
    RegDeleteKeyIncludingSubkeys(HKCU, LegacyUninstallSubKey);
  Log('Legacy fallback retirement finished');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  DefaultNewDir, CurDir: String;
begin
  DefaultNewDir := ExpandConstant('{localappdata}\Programs\WindowsDock');
  CurDir := TrimDirSlash(WizardDirValue);

  // 1.1.x 在线更新会把当前 exe 目录经 /DIR= 传进来（例如 D:\MacDock 或 ...\Programs\MacDock）。
  // 只有当目标目录恰好是旧安装目录（或未显式改目录时的旧默认目录）时才纠正回标准新路径；
  // 用户自己在向导里另选的新目录不受影响。
  if LegacyProgramDetected and
     ((LegacyInstallDir <> '') and (CompareText(CurDir, LegacyInstallDir) = 0) or
      (CompareText(CurDir, ExpandConstant('{localappdata}\Programs\MacDock')) = 0)) then
  begin
    WizardForm.DirEdit.Text := DefaultNewDir;
    Log('Legacy upgrade: install dir redirected to default ' + DefaultNewDir);
  end;

  MigrateLegacyUserData(ExpandConstant('{userappdata}\MacDock'), ExpandConstant('{userappdata}\WindowsDock'));

  if LegacyProgramDetected then
  begin
    try
      if not RunLegacyOfficialUninstaller() then
        FallbackRetireLegacyInstall;
      // 官方卸载器之后也扫一遍残余自启/旧快捷方式（幂等，且只碰旧名）。
      CleanupLegacyAutostartAndShortcuts();
    except
      Log('Legacy retirement exception: ' + GetExceptionMessage);
      try
        FallbackRetireLegacyInstall();
      except
        Log('Legacy fallback exception: ' + GetExceptionMessage);
      end;
    end;
  end;

  Result := '';
end;

function InitializeSetup(): Boolean;
begin
  QueryLegacyState();
  if LegacyProgramDetected then
    Log('Legacy MacDock installation detected: will migrate and retire automatically');
  Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  AutoStartParam: String;
  ResultCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    { 自启是一个安装选项：勾选就写好 Run 键并创建登录计划任务；
      取消就清掉旧的 Run 键/任务/禁用位。都走应用自己的 CLI，保持和设置窗口同一套逻辑。 }
    if WizardSilent then
      AutoStartParam := '--set-autostart keep'
    else if WizardIsTaskSelected('autostart') then
      AutoStartParam := '--set-autostart on'
    else
      AutoStartParam := '--set-autostart off';
    if Exec(ExpandConstant('{app}\{#AppExe}'), AutoStartParam, ExpandConstant('{app}'),
        SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      Log('Autostart: ' + AutoStartParam + ' -> exit ' + IntToStr(ResultCode))
    else
      Log('Autostart: could not run ' + ExpandConstant('{app}\{#AppExe}'));
  end;
end;

function RelaunchAfterUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;
