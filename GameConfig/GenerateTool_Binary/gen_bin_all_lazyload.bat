@echo off
setlocal
pushd "%~dp0"
echo %CD%

:: 子脚本不暂停；调用方没有设置 AUTO_CONTINUE 时，两端都结束后暂停一次
set "PAUSE_AT_END="
if not defined AUTO_CONTINUE set "PAUSE_AT_END=1"
set "AUTO_CONTINUE=1"
set "GEN_EXIT_CODE=0"

call "%~dp0gen_bin_client_lazyload.bat"
if not "%ERRORLEVEL%"=="0" (
    echo [ERROR] client export failed
    set "GEN_EXIT_CODE=1"
)
call "%~dp0gen_bin_server_lazyload.bat"
if not "%ERRORLEVEL%"=="0" (
    echo [ERROR] server export failed
    set "GEN_EXIT_CODE=1"
)

if defined PAUSE_AT_END pause

popd
endlocal & exit /b %GEN_EXIT_CODE%
