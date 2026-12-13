@echo off
:: 用法：gen_bin.bat <client|server|all> <standard|lazyload>
:: all 先客户端后服务端，任一端失败即非零退出；未设置 AUTO_CONTINUE 时只在结束时暂停一次。
setlocal
pushd "%~dp0"
echo %CD%

set "GEN_SIDE=%~1"
set "GEN_MODE=%~2"
set "GEN_EXIT_CODE=1"
set "TEMPLATE_SUFFIX="
if "%GEN_MODE%"=="lazyload" set "TEMPLATE_SUFFIX=_LazyLoad"
if not "%GEN_MODE%"=="lazyload" if not "%GEN_MODE%"=="standard" goto usage
if not "%GEN_SIDE%"=="client" if not "%GEN_SIDE%"=="server" if not "%GEN_SIDE%"=="all" goto usage

if not exist "%~dp0path_define.bat" (
    echo [ERROR] path_define.bat not found in %~dp0
    goto end
)
call "%~dp0path_define.bat"

set "GEN_EXIT_CODE=0"
if "%GEN_SIDE%"=="server" goto server_side
call :export_client
if not "%ERRORLEVEL%"=="0" (
    echo [ERROR] client export failed
    set "GEN_EXIT_CODE=1"
)
:server_side
if "%GEN_SIDE%"=="client" goto end
call :export_server
if not "%ERRORLEVEL%"=="0" (
    echo [ERROR] server export failed
    set "GEN_EXIT_CODE=1"
)
goto end

:usage
echo Usage: gen_bin.bat ^<client^|server^|all^> ^<standard^|lazyload^>

:end
if not defined AUTO_CONTINUE pause

popd
endlocal & exit /b %GEN_EXIT_CODE%


:export_client
call :copy_bridge "%CONF_ROOT%\CustomTemplate\Client\Bin\ConfigSystem.cs" "%WORKSPACE%\GameUnity\Assets\Scripts\HotFix\GameProto\ConfigSystem.cs"
if not "%ERRORLEVEL%"=="0" exit /b 1
call :copy_bridge "%CONF_ROOT%\CustomTemplate\Client\Bin\ExternalTypeUtil.cs" "%WORKSPACE%\GameUnity\Assets\Scripts\HotFix\GameProto\ExternalTypeUtil.cs"
if not "%ERRORLEVEL%"=="0" exit /b 1

:: 前置：把含 #xxx-xxx sheet 的表拆成独立 # 文件，供 Luban 原生 auto-import 成表
:: python "%CONF_ROOT%\Tools\split_sheets.py" --datas "%CONF_ROOT%\Datas"

dotnet "%LUBAN_DLL%" ^
    -t client ^
    -c cs-bin ^
    -d bin ^
    -d json ^
    --conf "%CONF_ROOT%\luban.conf" ^
    --strict ^
    --customTemplateDir "%CONF_ROOT%\CustomTemplate\Client\CustomTemplate_Client%TEMPLATE_SUFFIX%" ^
    -x tableImporter.name=default ^
    -x code.lineEnding=lf ^
    -x data.lineEnding=lf ^
    -x "outputCodeDir=%CLIENT_CODE_OUTPATH%" ^
    -x "bin.outputDataDir=%CLIENT_BIN_DATA_OUTPATH%" ^
    -x "json.outputDataDir=%CLIENT_JSON_DATA_OUTPATH%" ^
    -x outputSaver.bin.cleanUpOutputDir=1 ^
    -x outputSaver.json.cleanUpOutputDir=1 ^
    -x outputSaver.cs-bin.cleanUpOutputDir=1
set "SIDE_EXIT_CODE=%ERRORLEVEL%"

:: 后置：清理本次生成的临时拆分文件，保持 Datas 干净
:: python "%CONF_ROOT%\Tools\split_sheets.py" --datas "%CONF_ROOT%\Datas" --clean

exit /b %SIDE_EXIT_CODE%


:export_server
call :copy_bridge "%CONF_ROOT%\CustomTemplate\Server\Bin\ConfigSystem.cs" "%WORKSPACE%\GameServer\Server\Entity\Generate\ConfigSystem.cs"
if not "%ERRORLEVEL%"=="0" exit /b 1

dotnet "%LUBAN_DLL%" ^
    -t server ^
    -c cs-bin ^
    -d bin ^
    -d json ^
    --conf "%CONF_ROOT%\luban.conf" ^
    --strict ^
    --customTemplateDir "%CONF_ROOT%\CustomTemplate\Server\CustomTemplate_Server%TEMPLATE_SUFFIX%" ^
    -x tableImporter.name=default ^
    -x code.lineEnding=lf ^
    -x data.lineEnding=lf ^
    -x "outputCodeDir=%SERVER_CODE_OUTPATH%" ^
    -x "bin.outputDataDir=%SERVER_BIN_DATA_OUTPATH%" ^
    -x "json.outputDataDir=%SERVER_JSON_DATA_OUTPATH%" ^
    -x outputSaver.bin.cleanUpOutputDir=1 ^
    -x outputSaver.json.cleanUpOutputDir=1 ^
    -x outputSaver.cs-bin.cleanUpOutputDir=1
exit /b %ERRORLEVEL%


:: 桥接文件：先建目标目录，再非交互复制单个文件
:copy_bridge
if not exist "%~dp2" mkdir "%~dp2"
copy /y "%~f1" "%~f2" >nul
if not "%ERRORLEVEL%"=="0" (
    echo [ERROR] bridge copy failed: "%~f1" to "%~f2"
    exit /b 1
)
exit /b 0
