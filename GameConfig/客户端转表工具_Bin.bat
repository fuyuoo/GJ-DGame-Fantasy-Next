@echo off
call "%~dp0GenerateTool_Binary\gen_bin_client_lazyload.bat"
exit /b %ERRORLEVEL%
