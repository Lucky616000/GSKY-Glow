$ErrorActionPreference='Stop'
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /out:GskyGlow.exe /r:"$fx\WPF\PresentationFramework.dll" /r:"$fx\WPF\PresentationCore.dll" /r:"$fx\WPF\WindowsBase.dll" /r:System.Xaml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Glow.cs
if($LASTEXITCODE){throw 'Build failed'}
