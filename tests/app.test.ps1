# Opens the real creature for a few seconds with temporary data and checks its behaviour.
#   powershell -STA -File tests\app.test.ps1
# To go faster, run both halves at the same time in two terminals: -Parte Basico and -Parte Amigos
param([ValidateSet('Todo', 'Basico', 'Amigos')][string]$Parte = 'Todo')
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

    if ($Parte -ne 'Amigos') {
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
    $reparto = (Get-Campo $panel 'ventana').FindName('Reparto')
    $reparto.RaiseEvent($clic)
    $ajustes = [IO.File]::ReadAllText((Join-Path $env:CRIATURA_DIR 'config.json')) | ConvertFrom-Json
    Test-Que 'el interruptor de repartir se enciende y se guarda' ($ajustes.repartir -eq $true -and "$((Get-Campo $panel 'marcaReparto').Visibility)" -eq 'Visible')
    $reparto.RaiseEvent($clic)
    Test-Que 'y se apaga' (-not (([IO.File]::ReadAllText((Join-Path $env:CRIATURA_DIR 'config.json')) | ConvertFrom-Json).repartir))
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

    }
    if ($Parte -ne 'Basico') {
    # juegos y gestos
    $tGesto = $ensamblado.GetType('CriaturaApp.Gesto')
    function Get-Gesto { "$((Get-Campo $cuerpo 'pose').Gesto)" }
    $cuerpo.Hacer([Enum]::Parse($tGesto, 'Come'), 1)
    Wait-Vida 0.5
    Test-Que 'come una galleta' ((Get-Gesto) -eq 'Come')
    Wait-Vida 2.9
    Test-Que 'al acabarla se pone contenta' ((Get-Gesto) -eq 'Caricia')
    $acariciar = $cuerpo.GetType().GetMethod('Acariciar', $banderas)
    Wait-Vida 1.4
    foreach ($donde in 250, 270, 250, 270, 250, 270) { $acariciar.Invoke($cuerpo, @([double]$donde)); Wait-Vida 0.06 }
    Test-Que 'ronronea si la acarician' ((Get-Gesto) -eq 'Caricia')
    Wait-Vida 1.5
    $acariciar.Invoke($cuerpo, @([double]250)); $acariciar.Invoke($cuerpo, @([double]270))
    Test-Que 'pasar el raton de largo no es una caricia' ((Get-Gesto) -ne 'Caricia')
    Set-Campo $cuerpo 'mareo' $true
    $cuerpo.GetType().GetMethod('Caer', $banderas).Invoke($cuerpo, @([double]0))
    Wait-Vida 0.6
    Test-Que 'se marea si la agitan' ((Get-Gesto) -eq 'Mareada')
    Wait-Vida 2.6

    # amigos: cada ayudante de Claude es uno
    $pandilla = $cuerpo.Pandilla
    function Get-Amigos { , (Get-Campo $pandilla 'amigos') }
    function Get-Ayudante([string]$id) { $pandilla.Ayudantes | Where-Object { $_.Id -eq $id } }
    Add-Evento 'piensa'
    Add-Evento 'usa' @{ c = 'agente'; g = 'criatura:lupa'; d = 'Buscar los formularios' }
    Add-Evento 'usa' @{ c = 'agente'; g = 'criatura:chispa'; d = 'Pasar las pruebas' }
    Add-Evento 'llega' @{ a = 'ag-chispa'; g = 'criatura:chispa' }
    Add-Evento 'llega' @{ a = 'ag-lupa'; g = 'criatura:lupa' }
    Add-Evento 'llega' @{ a = 'ag-lupa2'; g = 'criatura:lupa' }
    Add-Evento 'usa' @{ c = 'agente'; g = 'criatura:lupa'; d = 'Leer los estilos' }
    Wait-Vida 0.6
    Test-Que 'cada ayudante tiene su amigo y su tarea' ((Get-Ayudante 'ag-lupa').Nombre -eq 'Lupa' -and (Get-Ayudante 'ag-lupa').Tarea -eq 'Buscar los formularios' -and (Get-Ayudante 'ag-chispa').Tarea -eq 'Pasar las pruebas')
    Test-Que 'una segunda Lupa lleva lazo y recibe su tarea aunque llegue tarde' ((Get-Ayudante 'ag-lupa2').Nombre -eq 'Lupi' -and (Get-Ayudante 'ag-lupa2').Tarea -eq 'Leer los estilos')
    Add-Evento 'usa' @{ a = 'ag-lupa'; g = 'criatura:lupa'; c = 'lee'; f = 'C:\proyectos\tienda\a.js' }
    Add-Evento 'usa' @{ a = 'ag-chispa'; g = 'criatura:chispa'; c = 'ejecuta'; d = 'npm test' }
    Wait-Vida 3.5
    $amigos = Get-Amigos
    $lupa = $amigos | Where-Object { "$($_.Especie)" -eq 'Lupa' -and -not $_.Lazo }
    Test-Que 'llegan los tres y se ponen a su lado' ($amigos.Count -eq 3 -and @($amigos | Where-Object { [Math]::Abs($_.X - (Get-Campo $cuerpo 'x')) -lt 200 -and [Math]::Abs($_.Y - (Get-Campo $cuerpo 'y')) -lt 2 }).Count -eq 3)
    Test-Que 'no se pisan entre ellos' (@($amigos | ForEach-Object { [Math]::Round($_.X / 30) } | Select-Object -Unique).Count -eq 3)
    Test-Que 'cada uno muestra lo que hace' ("$(Get-Campo $lupa 'animo')" -eq 'Lee')
    Test-Que 'lo de un ayudante no cambia su animo' ("$($cuerpo.Animo)" -in 'Piensa', 'Agente')

    Add-Evento 'permiso' @{ a = 'ag-chispa'; c = 'ejecuta' }
    Wait-Vida 0.4
    Add-Evento 'usa' @{ a = 'ag-lupa'; g = 'criatura:lupa'; c = 'busca' }
    Wait-Vida 1.8
    Test-Que 'el permiso de un amigo no se pierde entre los demas' ("$($cuerpo.Animo)" -eq 'Permiso' -and (Get-Campo $cuerpo 'globo') -match 'Chispa')
    Add-Evento 'hizo' @{ a = 'ag-chispa'; g = 'criatura:chispa'; c = 'ejecuta' }
    Wait-Vida 0.5
    Test-Que 'al resolverse deja de avisar' ("$($cuerpo.Animo)" -ne 'Permiso' -and "$($cuerpo.Sesiones[0].Estado)" -ne 'PidePermiso')

    Add-Evento 'termina'
    Wait-Vida 0.5
    Test-Que 'no dice que termino si sus amigos siguen' ("$($cuerpo.Animo)" -eq 'Normal' -and (Get-Gesto) -eq 'Anima')
    foreach ($id in 'ag-lupa', 'ag-lupa2', 'ag-chispa') { Add-Evento 'vuelve' @{ a = $id } }
    Wait-Vida 0.5
    Test-Que 'cuando vuelven queda anotado quien hizo que' ($pandilla.Ayudantes.Count -eq 0 -and @($cuerpo.Actividad | Where-Object { $_.Tipo -eq 'vuelve' -and $_.Quien -eq 'Lupa' -and $_.Detalle -eq 'Buscar los formularios' }).Count -eq 1)
    Add-Evento 'usa' @{ a = 'ag-lupa'; g = 'criatura:lupa'; c = 'lee' }
    Wait-Vida 0.4
    Test-Que 'un aviso atrasado no lo trae de vuelta' ($pandilla.Ayudantes.Count -eq 0)
    Add-Evento 'termina'
    Wait-Vida 0.6
    Test-Que 'lo celebran juntos' ((Get-Gesto) -eq 'Baila' -and "$((Get-Campo $lupa 'pose').Gesto)" -eq 'Baila')
    # A veces hacen otro gesto al azar antes de irse: se espera a que salgan, con un tope.
    for ($i = 0; $i -lt 30 -and (Get-Amigos).Count -gt 0; $i++) { Wait-Vida 0.5 }
    Test-Que 'despues se despiden y se van' ((Get-Amigos).Count -eq 0)

    Add-Evento 'llega' @{ a = 'ag-largo'; g = 'general-purpose' }
    Add-Evento 'interrumpe'
    1..9 | ForEach-Object { Add-Evento 'llega' @{ a = "ag-$_"; g = 'general-purpose' } }
    Wait-Vida 0.6
    Test-Que 'con muchos ayudantes caben seis en pantalla y se cuentan todos' ($pandilla.Ayudantes.Count -eq 10 -and (Get-Amigos).Count -eq 6)
    (Get-Ayudante 'ag-largo').Duda = [DateTime]::Now.AddSeconds(-30)
    (Get-Ayudante 'ag-1').Ultimo = [DateTime]::Now.AddMinutes(-11)
    Wait-Vida 0.4
    Test-Que 'los que se quedaron sin noticias se van' ($null -eq (Get-Ayudante 'ag-largo') -and $null -eq (Get-Ayudante 'ag-1'))
    Add-Evento 'fin'
    Wait-Vida 0.4
    Test-Que 'al cerrar la conversacion no queda ninguno trabajando' ($pandilla.Ayudantes.Count -eq 0)
    }
    if ($Parte -ne 'Amigos') {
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

    }
    $errores = Join-Path $env:CRIATURA_DIR 'errores.log'
    Test-Que 'sin errores internos' (-not (Test-Path $errores))
    if (Test-Path $errores) { Get-Content $errores -TotalCount 15 }
}
finally {
    Remove-Item -LiteralPath $env:CRIATURA_DIR -Recurse -Force
}
"fallos: $script:fallos"
exit $script:fallos
