# Starts the desktop creature from the C# sources next to this file, so there is nothing to
# install and no .exe to ship. The Windows compiler writes a temporary .dll and deletes it.
param([switch]$Llamar, [switch]$SoloCompilar)

$ErrorActionPreference = 'Stop'
$casa = $env:CRIATURA_DIR
if (-not $casa) { $casa = Join-Path $env:USERPROFILE '.criatura' }

try {
    $nombres = 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml', 'System.Core', 'System.Xml', 'System.Web.Extensions'
    $opciones = New-Object System.CodeDom.Compiler.CompilerParameters
    $opciones.GenerateInMemory = $true
    [void]$opciones.ReferencedAssemblies.Add('System.dll')
    foreach ($nombre in $nombres) {
        $ensamblado = [Reflection.Assembly]::LoadWithPartialName($nombre)
        [void]$opciones.ReferencedAssemblies.Add($ensamblado.Location)
    }

    $fuentes = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name | ForEach-Object {
        [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8)
    })
    $compilador = New-Object Microsoft.CSharp.CSharpCodeProvider
    $resultado = $compilador.CompileAssemblyFromSource($opciones, [string[]]$fuentes)
    if ($resultado.Errors.HasErrors) {
        throw (($resultado.Errors | Where-Object { -not $_.IsWarning } | ForEach-Object { $_.ToString() }) -join "`n")
    }

    if ($SoloCompilar) { return $resultado.CompiledAssembly }
    $resultado.CompiledAssembly.GetType('CriaturaApp.Programa').GetMethod('Iniciar').Invoke($null, @($PSScriptRoot, [bool]$Llamar))
}
catch {
    [void](New-Item -ItemType Directory -Force -Path $casa)
    Add-Content -LiteralPath (Join-Path $casa 'errores.log') -Value "$(Get-Date -Format o) app $($_.Exception)" -Encoding UTF8
    throw
}
