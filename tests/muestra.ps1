# Dibuja todas las poses de la criatura en una imagen PNG, sin abrir ninguna ventana. Sirve para revisar el
# aspecto y para crear el icono.
#   powershell -STA -File tests\muestra.ps1 -Salida poses.png
#   powershell -STA -File tests\muestra.ps1 -Salida gestures.png -Hoja Gestos
#   powershell -STA -File tests\muestra.ps1 -Salida friends.png -Hoja Amigos
#   powershell -STA -File tests\muestra.ps1 -Salida icon.png -Icono
param([Parameter(Mandatory)][string]$Salida, [double]$Celda = 6, [switch]$Icono, [ValidateSet('Animos', 'Gestos', 'Amigos')][string]$Hoja = 'Animos')

# Compila el código de la criatura y busca los tipos que hacen falta para dibujar.
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot '..\plugins\criatura\app\Criatura.ps1'
$ensamblado = & $app -SoloCompilar
$tDibujo = $ensamblado.GetType('CriaturaApp.Dibujo')
$tPose = $ensamblado.GetType('CriaturaApp.Pose')
$tAnimo = $ensamblado.GetType('CriaturaApp.Animo')
$tColores = $ensamblado.GetType('CriaturaApp.Colores')
$tGesto = $ensamblado.GetType('CriaturaApp.Gesto')
$tEspecie = $ensamblado.GetType('CriaturaApp.Especie')

# El lienzo, sin suavizar los bordes para que los píxeles queden nítidos, y el tamaño de cada casilla.
$visual = New-Object Windows.Media.DrawingVisual
[Windows.Media.RenderOptions]::SetEdgeMode($visual, 'Aliased')
$dc = $visual.RenderOpen()
$fondo = New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromRgb(58, 64, 74))
$anchoCelda = 200; $altoCelda = 190; $columnas = 5
# Qué se dibuja en cada hoja: los ánimos, los gestos o los amigos. Para el icono, una sola pose grande.
$animos = [Enum]::GetNames($tAnimo) + 'Camina', 'Asoma'
if ($Hoja -eq 'Gestos') { $animos = [Enum]::GetNames($tGesto) }
if ($Hoja -eq 'Amigos') { $animos = foreach ($quien in 'Lupa', 'Tecla', 'Chispa') { foreach ($que in 'Normal', 'Busca', 'Escribe', 'Feliz', 'Lazo') { "$quien $que" } } }
if ($Icono) {
    $anchoCelda = 512; $altoCelda = 512; $columnas = 1; $animos = @('Escribe'); $Celda = 24
    $fondo = New-Object Windows.Media.SolidColorBrush ([Windows.Media.Color]::FromRgb(43, 36, 64))
}
# Calcula cuántas filas hacen falta y pinta el fondo.
$filas = [Math]::Ceiling($animos.Count / $columnas)
$dc.DrawRectangle($fondo, $null, (New-Object Windows.Rect 0, 0, ($anchoCelda * $columnas), ($altoCelda * $filas)))

# Una casilla por pose. Todas usan el mismo instante, para que dos imágenes se puedan comparar píxel a
# píxel.
for ($i = 0; $i -lt $animos.Count; $i++) {
    $x = ($i % $columnas) * $anchoCelda; $y = [Math]::Floor($i / $columnas) * $altoCelda
    $pose = [Activator]::CreateInstance($tPose)
    $pose.Tiempo = 1.15
    # Prepara la pose según el nombre de la casilla.
    switch ($animos[$i]) {
        'Camina' { $pose.Camina = $true; $pose.MiraX = 1 }
        'Asoma' { $pose.Hundida = 0.38; $pose.MiraX = -1 }
        default {
            if ($Hoja -eq 'Gestos') { $pose.Gesto = [Enum]::Parse($tGesto, $animos[$i]); $pose.GestoT = 1.15 }
            elseif ($Hoja -eq 'Amigos') {
                $quien, $que = $animos[$i] -split ' '
                $pose.Especie = [Enum]::Parse($tEspecie, $quien)
                if ($que -eq 'Lazo') { $pose.Lazo = $true; $pose.Animo = [Enum]::Parse($tAnimo, 'Ejecuta') } else { $pose.Animo = [Enum]::Parse($tAnimo, $que) }
            }
            else { $pose.Animo = [Enum]::Parse($tAnimo, $animos[$i]) }
        }
    }
    # Dibuja a la criatura con los pies en la parte baja de su casilla y recorta lo que se salga.
    $margen = if ($Icono) { 80 } else { 20 }
    $pies = New-Object Windows.Point ($x + $anchoCelda / 2), ($y + $altoCelda - $margen)
    $dc.PushClip((New-Object Windows.Media.RectangleGeometry (New-Object Windows.Rect $x, $y, $anchoCelda, ($altoCelda - $margen))))
    [void]$tDibujo.GetMethod('Criatura').Invoke($null, [object[]]@($dc.PSObject.BaseObject, $pose.PSObject.BaseObject, $pies.PSObject.BaseObject, $Celda))
    if ($Icono) { $dc.Pop(); continue }
    # Encima, un globo con el nombre de la pose y el color de su antena. El icono no lo lleva.
    $limites = New-Object Windows.Rect ($x + 4), ($y + 4), ($anchoCelda - 8), ($altoCelda - 8)
    $borde = $tColores.GetMethod('Antena').Invoke($null, @($pose.Animo))
    $punta = New-Object Windows.Point ($x + $anchoCelda / 2), ($y + 62)
    [void]$tDibujo.GetMethod('Globo').Invoke($null, [object[]]@($dc.PSObject.BaseObject, $animos[$i], $punta.PSObject.BaseObject, $limites.PSObject.BaseObject, $borde.PSObject.BaseObject))
    $dc.Pop()
}
$dc.Close()

# Convierte el dibujo en una imagen y la guarda.
$mapa = New-Object Windows.Media.Imaging.RenderTargetBitmap ($anchoCelda * $columnas), ($altoCelda * $filas), 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
$mapa.Render($visual)
$png = New-Object Windows.Media.Imaging.PngBitmapEncoder
$png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($mapa))
$archivo = [IO.File]::Create($Salida)
$png.Save($archivo)
$archivo.Close()
