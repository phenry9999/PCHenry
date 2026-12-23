Settings = C:\GitHub\PCHenry\Dev\Skyworks.ScreenSaver\publish\Skyworks.ScreenSaver.exe
Settings = & "C:\GitHub\PCHenry\Dev\Skyworks.ScreenSaver\publish\Skyworks.ScreenSaver.exe" /c
SCR = & "C:\GitHub\PCHenry\Dev\Skyworks.ScreenSaver\publish\Skyworks.ScreenSaver.exe" /s
SCR = & "C:\GitHub\PCHenry\Dev\Skyworks.ScreenSaver\publish\Skyworks.ScreenSaver.scr"



deploy to Windows
Skyworks.ScreenSaver, right click and pulish
or
dotnet publish C:\GitHub\PCHenry\Dev\Skyworks.ScreenSaver\Skyworks.ScreenSaver\Skyworks.ScreenSaver.csproj -c Release -o C:\GitHub\PCHenry\Dev\Skyworks.ScreenSaver\publish -p:InstallScreenSaver=true