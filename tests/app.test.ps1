# Opens the real creature for a few seconds with temporary data and checks its behaviour.
#   powershell -STA -File tests\app.test.ps1
$ErrorActionPreference = 'Stop'
$env:CRIATURA_DIR = Join-Path ([IO.Path]::GetTempPath()) ('criatura-' + [Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory $env:CRIATURA_DIR)
$carpeta = (Resolve-Path (Join-Path $PSScriptRoot '..\plugins\criatura\app')).Path
$ensamblado = & (Join-Path $carpeta 'Criatura.ps1') -SoloCompilar
$banderas = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$script:fallos = 0

function Test-Que([string]$nombre, [bool]$bien) {
    if ($bien) { "ok    $nombre" } else { $script:fallos++; "FALLO $nombre" }
}
function Get-Campo($objeto, [string]$nombre) { $objeto.GetType().GetField($nombre, $banderas).GetValue($objeto) }
function Set-Campo($objeto, [string]$nombre, $valor) { $objeto.GetType().GetField($nombre, $banderas).SetValue($objeto, $valor) }
function Invoke-Metodo($objeto, [string]$nombre) { [void]$objeto.GetType().GetMethod($nombre, $banderas, $null, @(), $null).Invoke($objeto, @()) }
function Wait-Vida([double]$segundos) {
    $marco = New-Object Windows.Threading.DispatcherFrame
    $reloj = New-Object Windows.Threading.DispatcherTimer
    $reloj.Interval = [TimeSpan]::FromSeconds($segundos)
    $reloj.Add_Tick({ $reloj.Stop(); $marco.Continue = $false }.GetNewClosure())
    $reloj.Start()
    [Windows.Threading.Dispatcher]::PushFrame($marco)
}
function Add-Evento([string]$tipo, [hashtable]$mas = @{}, [double]$haceMinutos = 0) {
    $t = [DateTimeOffset]::UtcNow.AddMinutes(-$haceMinutos).ToUnixTimeMilliseconds()
    $evento = @{ t = $t; e = $tipo; s = 'sesion-a'; p = 'C:\proyectos\tienda' }
    foreach ($clave in $mas.Keys) { $evento[$clave] = $mas[$clave] }
    [IO.File]::AppendAllText((Join-Path $env:CRIATURA_DIR 'eventos.jsonl'), ((ConvertTo-Json $evento -Compress) + "`n"))
}
function Get-Ideas([string]$estado) {
    @(Get-ChildItem (Join-Path $env:CRIATURA_DIR "ideas\$estado") -Filter *.json | ForEach-Object { [IO.File]::ReadAllText($_.FullName) | ConvertFrom-Json })
}

try {
    Add-Evento 'sesion'
    $aplicacion = New-Object Windows.Application
    $aplicacion.ShutdownMode = 'OnExplicitShutdown'
    $cuerpo = [Activator]::CreateInstance($ensamblado.GetType('CriaturaApp.Cuerpo'), @($carpeta))
    $cuerpo.Nacer($false)
    Wait-Vida 1
    Test-Que 'recuerda la sesion abierta' ($cuerpo.Sesiones.Count -eq 1 -and $cuerpo.Sesiones[0].Nombre -eq 'tienda')

    # panel e ideas
    $cuerpo.Llamar()
    Wait-Vida 1.5
    $panel = Get-Campo $cuerpo 'panel'
    $texto = Get-Campo $panel 'texto'
    $enviar = Get-Campo $panel 'enviar'
    $clic = New-Object Windows.RoutedEventArgs ([Windows.Controls.Primitives.ButtonBase]::ClickEvent)
    Test-Que 'al llamarla se abre el panel' $cuerpo.PanelAbierto
    Test-Que 'se sienta encima del panel' ([Math]::Abs((Get-Campo $cuerpo 'y') - $panel.Top) -lt 2)
    Test-Que 'no se puede enviar vacio' (-not $enviar.IsEnabled)
    $texto.Text = "  Agrega un buscador`ncon filtros  "
    $enviar.RaiseEvent($clic)
    $idea = (Get-Ideas 'pendientes')[0]
    Test-Que 'la idea va a la sesion abierta' ($idea.para -eq 'sesion-a' -and $idea.texto -eq "Agrega un buscador`ncon filtros")
    Test-Que 'el cuadro queda limpio' ($texto.Text -eq '')

    Set-Campo $panel 'destino' '@guardar'
    $texto.Text = 'Para otro dia'
    $enviar.RaiseEvent($clic)
    Test-Que 'guardar para despues no tiene destinatario' (@(Get-Ideas 'pendientes' | Where-Object { $_.para -eq '' }).Count -eq 1)
    Add-Evento 'fin'
    Wait-Vida 0.5
    $guardadas = @((Get-Campo $panel 'ideas').Children | Where-Object { $_.Children.Count -eq 3 -and $_.Children[2].Children.Count -eq 2 -and $_.Children[2].Children[0] -is [Windows.Controls.Button] })
    Test-Que 'si la sesion se cierra, su idea se puede reenviar' ($guardadas.Count -eq 2)
    $panel.Ocultar()

    # reacciones
    Add-Evento 'usa' @{ c = 'escribe'; f = 'C:\proyectos\tienda\app.js' }
    Wait-Vida 0.6
    Test-Que 'escribe cuando Claude escribe' ("$($cuerpo.Animo)" -eq 'Escribe')
    Add-Evento 'permiso' @{ c = 'ejecuta' }
    Wait-Vida 0.6
    Test-Que 'no alarma por un permiso que se resuelve solo' ("$($cuerpo.Animo)" -ne 'Permiso')
    Wait-Vida 1.6
    Test-Que 'avisa si el permiso sigue esperando' ("$($cuerpo.Animo)" -eq 'Permiso')
    Add-Evento 'termina'
    Wait-Vida 0.6
    Test-Que 'celebra al terminar' ("$($cuerpo.Animo)" -eq 'Feliz')
    Wait-Vida 4.2
    Test-Que 'vuelve a la calma' ("$($cuerpo.Animo)" -eq 'Normal')

    # esconderse
    $cuerpo.Esconderse()
    Set-Campo $cuerpo 'sigDecision' ([double]9999)
    Wait-Vida 1.5
    Test-Que 'se esconde y se asoma' ((Get-Campo $cuerpo 'hundida') -gt 0.3)

    # una sesion que se corto de golpe hace 20 minutos
    Add-Evento 'piensa' @{ s = 'sesion-b' } 20
    Wait-Vida 0.8
    Test-Que 'una sesion muerta no la deja pensando' ("$($cuerpo.Animo)" -eq 'Normal')

    # seguridad: datos manipulados en ~/.criatura
    Add-Evento 'sesion' @{ s = '..\..\fuera' }
    Wait-Vida 0.6
    Test-Que 'ignora un id de sesion que intenta salir de la carpeta' (@($cuerpo.Sesiones | Where-Object { $_.Id -match 'fuera' }).Count -eq 0)
    $ventanas = $ensamblado.GetType('CriaturaApp.Ventanas')
    $estaticas = [Reflection.BindingFlags]'Static,NonPublic'
    $ruta = $ventanas.GetMethod('RutaLocal', $estaticas)
    $enlace = $ventanas.GetMethod('EnlaceSeguro', $estaticas)
    $malas = @('\\equipo\carpeta\a.js', '//equipo/a.js', '--install-extension', 'a.js', "C:\a`nb.js", '') | Where-Object { $ruta.Invoke($null, @([string]$_)) }
    Test-Que 'solo abre rutas locales' (@($malas).Count -eq 0 -and $ruta.Invoke($null, @('C:\proyectos\tienda\app.js')))
    $malos = @('calc.exe', 'C:\Windows\System32\calc.exe', 'file:///C:/a.exe', 'https://example.com', "vscode://a`nb", '') | Where-Object { $enlace.Invoke($null, @([string]$_)) }
    Test-Que 'solo abre enlaces de Claude y VS Code' (@($malos).Count -eq 0 -and $enlace.Invoke($null, @('vscode://anthropic.claude-code/open?prompt=hola')))
    Add-Evento 'integridad' @{ n = 1 }
    Wait-Vida 0.6
    Test-Que 'avisa si cambiaron sus archivos' ("$($cuerpo.Animo)" -eq 'Triste')

    $errores = Join-Path $env:CRIATURA_DIR 'errores.log'
    Test-Que 'sin errores internos' (-not (Test-Path $errores))
    if (Test-Path $errores) { Get-Content $errores -TotalCount 15 }
}
finally {
    Remove-Item -LiteralPath $env:CRIATURA_DIR -Recurse -Force
}
"fallos: $script:fallos"
exit $script:fallos
