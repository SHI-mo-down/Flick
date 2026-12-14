Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor zlib
!include MUI2.nsh
!include x64.nsh
!include WinVer.nsh
!include FileFunc.nsh

!ifdef SIGNTOOL
  !uninstfinalize '"${SIGNTOOL}" sign /sha1 ${THUMBPRINT} /fd SHA256 /tr "${TIMESTAMP_URL}" /td SHA256 "%1"' = 0
!endif

!define APP_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\FLICK"
!define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define HOME "https://github.com/SHI-mo-down/Flick"
!define MUI_ICON "..\assets\branding\flick.ico"
!define MUI_UNICON "..\assets\branding\flick.ico"

Name "FLICK"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\FLICK"
BrandingText "FLICK  ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "FLICK"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "FLICK 安装程序"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "FLICK contributors"

!define MUI_WELCOMEPAGE_TITLE "安装 FLICK  ${VERSION}"
!define MUI_WELCOMEPAGE_TEXT "在屏幕边缘查看 CPU、内存和剪贴板摘要。$\r$\n$\r$\n程序仅为当前用户安装，并会添加开始菜单快捷方式。更新时会保留个人设置。$\r$\n$\r$\n安装位置$\r$\n$INSTDIR"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\Flick.exe"
!define MUI_FINISHPAGE_RUN_TEXT "启动 FLICK"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "卸载后将保留个人设置。如果启用过管理员清理，请先在 FLICK 右键菜单中选择「撤销管理员授权」，再退出程序。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

!macro RequireClosed
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\FLICK_SINGLE_INSTANCE") p.r0'
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK|MB_ICONEXCLAMATION "请先右键竖轨或托盘图标，选择「退出 FLICK」，然后重试。" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
!macroend

Function .onInit
  ${IfNot} ${AtLeastWin10}
  ${OrIfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "FLICK 需要 Windows 10 或更新的 64 位系统。" /SD IDOK
    Abort
  ${EndIf}
  !insertmacro RequireClosed
FunctionEnd

Function un.onInit
  !insertmacro RequireClosed
FunctionEnd

Section "FLICK"
  SetRegView 64
  SetOutPath "$INSTDIR"
  File "${PAYLOAD}\Flick.exe"
  File "${PAYLOAD}\ThirdPartyNotices.txt"
  ClearErrors
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\FLICK.lnk" "$INSTDIR\Flick.exe"
  WriteRegStr HKCU "${APP_KEY}" "DisplayName" "FLICK"
  WriteRegStr HKCU "${APP_KEY}" "Publisher" "FLICK"
  WriteRegStr HKCU "${APP_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${APP_KEY}" "DisplayIcon" "$INSTDIR\Flick.exe"
  WriteRegStr HKCU "${APP_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${APP_KEY}" "URLInfoAbout" "${HOME}"
  WriteRegStr HKCU "${APP_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${APP_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${APP_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${APP_KEY}" "NoRepair" 1
  ${If} ${Errors}
    MessageBox MB_OK|MB_ICONSTOP "未能完整写入卸载信息或开始菜单快捷方式。请检查当前账户的写入权限，或改用便携版。" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKCU "${APP_KEY}" "EstimatedSize" "$0"
SectionEnd

Section "Uninstall"
  SetRegView 64
  ReadRegStr $0 HKCU "${RUN_KEY}" "FLICK"
  ${If} $0 == '"$INSTDIR\Flick.exe"'
    DeleteRegValue HKCU "${RUN_KEY}" "FLICK"
  ${EndIf}
  DeleteRegKey HKCU "${APP_KEY}"
  Delete "$SMPROGRAMS\FLICK.lnk"
  Delete "$INSTDIR\Flick.exe"
  Delete "$INSTDIR\ThirdPartyNotices.txt"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
