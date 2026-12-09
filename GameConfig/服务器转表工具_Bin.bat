@echo off
call "%~dp0GenerateTool_Binary\gen_bin_server_lazyload.bat"
exit /b %ERRORLEVEL%
