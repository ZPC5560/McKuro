; McKuro · 鸣潮启动器 — Inno Setup 安装脚本
; 由 GitHub Actions (setup job) 在 Windows runner 上编译为 Setup.exe
; 本地调试: 安装 Inno Setup 6 后运行 ISCC.exe setup.iss

#ifndef MyAppVersion
  #define MyAppVersion "1.4.0.1"
#endif
#ifndef MyAppPublishDir
  #define MyAppPublishDir "..\src\McKuro\bin\Release\net11.0\win-x64\publish"
#endif

#define MyAppName "McKuro · 鸣潮启动器"
#define MyAppExeName "McKuro.exe"

[Setup]
AppId={{8E4B7C2A-5D3F-4A9B-B6C1-2E7F0D9A4C55}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}
DisableDirPage=no
AppPublisher=McKuro
DefaultDirName={code:DefaultDir}
DefaultGroupName=McKuro
UninstallDisplayIcon={app}\{#MyAppExeName}
; 静默更新支持:安装器自动关闭运行中的 McKuro,装完自动重启(应用内自更新传 /VERYSILENT 即零向导)
CloseApplications=yes
RestartApplications=yes
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
OutputDir=..\artifacts\setup
OutputBaseFilename=McKuro-setup-{#MyAppVersion}
SetupIconFile=..\src\McKuro\Assets\app.ico
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; 允许命令行切到当前用户安装(/CURRENTUSER,无需 UAC):
; 无管理员权限的用户也能静默更新;向导模式不弹权限选择框,保持默认全用户安装
PrivilegesRequiredOverridesAllowed=commandline

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; 排除调试符号/静态库/运行期日志,与 zip 绿色包口径一致
Source: "{#MyAppPublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.lib,logs\*"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; 只移除旧运行库。用户导入的 live2d 模型、日志及其他自备文件必须保留。
Type: files; Name: "{app}\libvlc.dll"; Check: IsMcKuroUpgrade
Type: files; Name: "{app}\libvlccore.dll"; Check: IsMcKuroUpgrade
Type: files; Name: "{app}\hostfxr.dll"; Check: IsMcKuroUpgrade
Type: files; Name: "{app}\hostpolicy.dll"; Check: IsMcKuroUpgrade
Type: files; Name: "{app}\coreclr.dll"; Check: IsMcKuroUpgrade

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{userappdata}\McKuro"
; Windows 下运行期日志写在 {app}\logs(见 AppServices.LogDir),Inno 只删自己装过的文件,
; 不声明这里会残留一个 logs\ 目录(原版 1.3.8.4 实测如此)。既然卸载已清 %APPDATA%\McKuro
; 用户数据,日志也一并清掉,避免卸载后留空壳目录。
Type: filesandordirs; Name: "{app}\logs"

[Code]
// 安装目录默认值:优先 McKuro 启动时自注册的当前安装目录(HKCU,覆盖 zip 便携版无卸载键的场景,
// 见 src\McKuro\Services\InstallLocationRegistry.cs);目录已不存在或从未注册则回退 Program Files。
// 经安装器装过的场景由 Inno 原生 UsePreviousAppDir(默认 yes)直接复用旧目录,优先级更高,不走这里。
function DefaultDir(Param: String): String;
var
  Registered: String;
begin
  // 调试构建也会写入 InstallPath，不能把开发目录当成用户安装目录。
  if RegQueryStringValue(HKCU, 'Software\McKuro', 'InstallPath', Registered)
     and (Registered <> '') and FileExists(AddBackslash(Registered) + '{#MyAppExeName}')
     and not FileExists(AddBackslash(Registered) + 'McKuro.runtimeconfig.json') then
    Result := Registered
  else
    Result := ExpandConstant('{autopf}\McKuro');
end;

function IsMcKuroUpgrade(): Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\{#MyAppExeName}'));
end;

// 卸载收尾:删掉 {app}\logs 后,InstallDelete 已执行完、但 {app} 自身可能留成空壳目录
// (Inno 先删 {app} 再跑 UninstallDelete,顺序由它决定,我们无法插队)。
// 这里在 usPostUninstall 阶段兜底:目录为空就整个删掉。
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Dir: String;
  FindRec: TFindRec;
  Empty: Boolean;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Dir := ExpandConstant('{app}');
    if not DirExists(Dir) then Exit;
    // 只在目录已经空掉时才删,避免误删用户自行放进来的文件
    Empty := True;
    if FindFirst(Dir + '\*', FindRec) then
    try
      repeat
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
        begin
          Empty := False;
          Break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
    if Empty then
      RemoveDir(Dir);
  end;
end;
