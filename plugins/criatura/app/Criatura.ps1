# Arranca la criatura del escritorio a partir de los archivos .cs de esta carpeta: no hay nada que instalar
# ni ningún .exe. El compilador de Windows escribe un .dll temporal y lo borra.
# Opciones: -Llamar hace que salga nada más arrancar; -SoloCompilar compila sin abrirla y lo usan las
# pruebas.
param([switch]$Llamar, [switch]$SoloCompilar)

# Cualquier error detiene el script, para que llegue al bloque que lo anota.
$ErrorActionPreference = 'Stop'
# Carpeta de datos: la de CRIATURA_DIR si existe (la usan las pruebas) o .criatura en la carpeta de la
# persona.
$casa = $env:CRIATURA_DIR
if (-not $casa) { $casa = Join-Path $env:USERPROFILE '.criatura' }

try {
    # Componentes de Windows que necesita el código: ventanas, dibujo y lectura de JSON. Se compila en
    # memoria y se indica dónde está cada uno.
    $nombres = 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml', 'System.Core', 'System.Xml', 'System.Web.Extensions'
    $opciones = New-Object System.CodeDom.Compiler.CompilerParameters
    $opciones.GenerateInMemory = $true
    [void]$opciones.ReferencedAssemblies.Add('System.dll')
    foreach ($nombre in $nombres) {
        $ensamblado = [Reflection.Assembly]::LoadWithPartialName($nombre)
        [void]$opciones.ReferencedAssemblies.Add($ensamblado.Location)
    }

    # Lee todos los .cs como UTF-8, para que las tildes no se estropeen, y los compila juntos.
    $fuentes = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Sort-Object Name | ForEach-Object {
        [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8)
    })
    $compilador = New-Object Microsoft.CSharp.CSharpCodeProvider
    $resultado = $compilador.CompileAssemblyFromSource($opciones, [string[]]$fuentes)
    # Si algo no compila, junta los errores en un solo mensaje y se detiene.
    if ($resultado.Errors.HasErrors) {
        throw (($resultado.Errors | Where-Object { -not $_.IsWarning } | ForEach-Object { $_.ToString() }) -join "`n")
    }

    # Las pruebas reciben aquí el código ya compilado. En el uso normal se llama a Programa.Iniciar, que
    # abre la ventana y se queda en marcha hasta que se cierra.
    if ($SoloCompilar) { return $resultado.CompiledAssembly }
    $resultado.CompiledAssembly.GetType('CriaturaApp.Programa').GetMethod('Iniciar').Invoke($null, @($PSScriptRoot, [bool]$Llamar))
}
catch {
    # Como no hay consola a la vista, el fallo se guarda en errores.log para poder consultarlo después.
    [void](New-Item -ItemType Directory -Force -Path $casa)
    Add-Content -LiteralPath (Join-Path $casa 'errores.log') -Value "$(Get-Date -Format o) app $($_.Exception)" -Encoding UTF8
    throw
}
