@echo off
rem Harmless test for BMC: adds one line to receipts.txt on the packager device and changes nothing else.
rem It works without the package's folder too, so a missing line proves that this step did not run.
set "TestFolder=%SystemDrive%\Program Files\PackagingTest"
set "Content=nothing"
if exist "%TestFolder%\Test.Sample\content.txt" set /p Content=<"%TestFolder%\Test.Sample\content.txt"
>>"%TestFolder%\receipts.txt" echo %DATE% %TIME% published %Content%
exit /b %ERRORLEVEL%
