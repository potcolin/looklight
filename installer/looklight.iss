; looklight Inno Setup 脚本
; 先用 dotnet publish 把程序发布到 ..\artifacts\publish，再用 ISCC 编译本脚本。
; 命令行见 README 或发布说明；版本号格式 x.y.z.b，package.ps1 每次打包会自动把构建号 b +1，也可以手动修改。

#define MyAppName "looklight"
#define MyAppVersion "1.0.0.2"
#define MyAppPublisher "potcolin"
#define MyAppExeName "looklight.exe"
#define PublishDir "..\artifacts\publish"
#define OutputDir "..\artifacts"

[Setup]
; AppId 是安装/升级的唯一标识，发布后不要再改，否则新旧版本会被当成两个程序
AppId={{B7C1D9E2-3A4F-4E6B-8C5D-2F7A9B1C3E5D}
AppName={#MyAppName}
AppVerName={#MyAppName} {#MyAppVersion}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 安装程序

; 按当前用户安装到 %LOCALAPPDATA%\Programs，全程不需要管理员权限；
; 程序和安装目录都不写数据（设置、历史、发音缓存都在 %APPDATA%\looklight）
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
UsePreviousAppDir=yes

; 只支持 64 位系统：发布目标是 win-x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; 程序单实例互斥体名称（App.xaml.cs 里的 SingleInstanceMutexName）：
; 升级/卸载时若程序还开着，会按此提示关闭
AppMutex=looklight.SingleInstance
CloseApplications=yes
RestartApplications=no

; 安装包外观
SetupIconFile=..\looklight\Resource\colin.ico
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename={#MyAppName}-{#MyAppVersion}-setup
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
LicenseFile=..\LICENSE

[Languages]
; 安装界面提供中英文，默认按系统语言选择
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; 发布目录里的所有文件（含 config.json）；*.pdb 是调试符号，不随安装包发布
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ValueName = 'looklight';

// 程序自己的「开机自启动」开关会写 HKCU\...\Run\looklight。
// 卸载时把它清掉，免得留下指向已删除程序的启动项；用户数据（设置、历史、缓存）保留。
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if RegValueExists(HKCU, RunKey, ValueName) then
      RegDeleteValue(HKCU, RunKey, ValueName);
  end;
end;
