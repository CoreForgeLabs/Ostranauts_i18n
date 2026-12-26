$ErrorActionPreference="Stop"
$G="C:\Game\steamapps\steamapps\common\Ostranauts"
$pay="F:\DEV2\ostra_i18n\Релиз\OstraI18n_v2.4.1\BepInEx_5"
$P="$G\BepInEx\plugins\OstraI18n"
$src="$pay\BepInEx\plugins\OstraI18n"
$bak="$G\BepInEx\i18n_backups\OstraI18n.bak_" + (Get-Date -Format "yyyyMMdd_HHmm")
New-Item -ItemType Directory -Force -Path (Split-Path $bak) | Out-Null
Copy-Item $P $bak -Recurse -Force
Write-Output ("бэкап: " + (Split-Path $bak -Leaf))
# синхронизация: удаляем из установки то, чего нет в релизе
$rel = Get-ChildItem $src -Recurse -File | ForEach-Object { $_.FullName.Substring($src.Length+1) }
$cur = Get-ChildItem $P -Recurse -File | ForEach-Object { $_.FullName.Substring($P.Length+1) }
$extra = $cur | Where-Object { $rel -notcontains $_ }
foreach($e in $extra){ Remove-Item -LiteralPath (Join-Path $P $e) -Force; Write-Output ("  - удалён устаревший: " + $e) }
Copy-Item "$src\*" $P -Recurse -Force
Write-Output ("файлов в плагине: " + (Get-ChildItem $P -Recurse -File).Count)
Copy-Item "$pay\*" $G -Recurse -Force -Exclude "BepInEx"
$cfg="$G\BepInEx\config\com.coreforge.ostra.i18n.cfg"
$c=Get-Content $cfg -Raw
$c=$c -replace "Diagnostics\s*=\s*true","Diagnostics = false"
Set-Content $cfg $c -Encoding UTF8 -NoNewline
Write-Output ((Select-String -Path $cfg -Pattern "^Diagnostics").Line)
Remove-Item "$P\autoload.flag" -Force -ErrorAction SilentlyContinue
Write-Output ("autoload.flag: " + (Test-Path "$P\autoload.flag"))
$repoDll="F:\DEV2\ostra_i18n\plugin\OstraI18n\bin\Release_v5\netstandard2.1\OstraI18n.dll"
$h1=(Get-FileHash "$P\OstraI18n.dll" -Algorithm SHA256).Hash.Substring(0,16)
$h2=(Get-FileHash $repoDll -Algorithm SHA256).Hash.Substring(0,16)
$h3=(Get-FileHash "$src\OstraI18n.dll" -Algorithm SHA256).Hash.Substring(0,16)
Write-Output ("dll install=$h1 repo=$h2 payload=$h3 равно=" + (($h1 -eq $h2) -and ($h2 -eq $h3)))
Write-Output ("installables в установке: " + (Test-Path "$P\langs\ru\data\installables.json"))