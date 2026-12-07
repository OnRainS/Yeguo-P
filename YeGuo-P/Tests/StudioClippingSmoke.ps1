$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$xml = [IO.File]::ReadAllText((Join-Path $root 'MainWindow.axaml'))
$ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
$ns.AddNamespace('x','http://schemas.microsoft.com/winfx/2006/xaml')
function Assert([bool]$test, [string]$message) { if (-not $test) { throw "FAIL: $message" } }
$styles = $xml.SelectNodes('//*[local-name()="Style"]')
$buttonStyle = @($styles | Where-Object {$_.GetAttribute('Selector') -eq 'Button.studio-compact'})[0]
$numericInner = @($styles | Where-Object {$_.GetAttribute('Selector') -eq 'NumericUpDown /template/ TextBox'})[0]
$colorHexStyle = @($styles | Where-Object {$_.GetAttribute('Selector') -eq 'TextBox.studio-color-hex'})[0]
Assert ($null -ne $colorHexStyle) 'compact hex TextBox override exists in 136px color bar'
Assert (@($colorHexStyle.ChildNodes | Where-Object {$_.LocalName -eq 'Setter' -and $_.GetAttribute('Property') -eq 'Padding' -and $_.GetAttribute('Value') -eq '4,0'}).Count -eq 1) 'seven-character hex input does not inherit 16px horizontal padding'
$menuStyle = @($styles | Where-Object {$_.GetAttribute('Selector') -eq 'Menu#StudioMainMenu > MenuItem'})[0]
$normalStyle = @($styles | Where-Object {$_.GetAttribute('Selector') -eq 'NumericUpDown.studio-normal-number /template/ TextBox'})[0]
$smallStyle = @($styles | Where-Object {$_.GetAttribute('Selector') -eq 'NumericUpDown.studio-small-number /template/ TextBox'})[0]
Assert ($null -ne $normalStyle -and $null -ne $smallStyle) 'normal and compact spinners have distinct template sizes'
Assert (@($normalStyle.ChildNodes | Where-Object {$_.LocalName -eq 'Setter' -and $_.GetAttribute('Property') -eq 'Height' -and $_.GetAttribute('Value') -eq '32'}).Count -eq 1) 'normal spinner inner edit exactly matches 32px outer height'
Assert (@($smallStyle.ChildNodes | Where-Object {$_.LocalName -eq 'Setter' -and $_.GetAttribute('Property') -eq 'Height' -and $_.GetAttribute('Value') -eq '24'}).Count -eq 1) 'compact spinner inner edit exactly matches 24px outer height'
foreach ($sp in $xml.SelectNodes('//*[local-name()="NumericUpDown"]')) {
    $outerH = $sp.GetAttribute('Height')
    if ($outerH -eq '32') { Assert (($sp.GetAttribute('Classes') -split '\s+') -contains 'studio-normal-number') '32px NumericUpDown needs 32px inner text editor' }
    if ($outerH -eq '24') { Assert (($sp.GetAttribute('Classes') -split '\s+') -contains 'studio-small-number') '24px NumericUpDown needs 24px inner text editor' }
}
Assert ($null -ne $menuStyle) 'top menu has compact horizontal padding'
Assert ($null -ne $buttonStyle) 'compact button override exists'
Assert ($null -ne $numericInner) 'numeric inner TextBox style exists'
$compactProps = @{}; foreach ($setter in $buttonStyle.ChildNodes) { if ($setter.LocalName -eq 'Setter') {$compactProps[$setter.GetAttribute('Property')]=$setter.GetAttribute('Value')} }
$numericProps = @{}; foreach ($setter in $numericInner.ChildNodes) { if ($setter.LocalName -eq 'Setter') {$numericProps[$setter.GetAttribute('Property')]=$setter.GetAttribute('Value')} }
Assert ($compactProps['MinHeight'] -eq '24' -and $compactProps['Padding'] -eq '0') '24px buttons override 32px global min and padding'
Assert ($numericProps['MinHeight'] -eq '0' -and $numericProps['Padding'] -eq '4,0') 'numeric template textbox no longer inherits global 40px min / 8px vertical padding'
$buttons = $xml.SelectNodes('//*[local-name()="Button"]')
$shortButtons = @($buttons | Where-Object {$_.GetAttribute('Height') -match '^\d+$' -and [int]$_.GetAttribute('Height') -lt 32})
foreach ($btn in $shortButtons) {
  $name = $btn.GetAttribute('Name','http://schemas.microsoft.com/winfx/2006/xaml')
  Assert (($btn.GetAttribute('Classes') -split '\s+') -contains 'studio-compact') "short button must opt out of global 32px MinHeight: $name"
}
$opts = $xml.SelectSingleNode('//*[@x:Name="StudioToolOptionsBar"]',$ns)
Assert ($null -ne $opts) 'context toolbar exists'
$scroll = $opts.SelectSingleNode(".//*[@x:Name='StudioToolOptionsScroll']",$ns)
Assert ($null -ne $scroll -and $scroll.GetAttribute('HorizontalScrollBarVisibility') -eq 'Auto') 'narrow ContextBar must provide reachable horizontal scrolling instead of clipped controls'
Assert ($scroll.GetAttribute('VerticalScrollBarVisibility') -eq 'Disabled') 'ContextBar stays one row and cannot grow into the canvas'
$toolRow = $scroll.SelectSingleNode('./*[local-name()="StackPanel"]')
Assert ($null -ne $toolRow -and $toolRow.GetAttribute('Orientation') -eq 'Horizontal') 'native tool controls stay on one horizontal strip without wrapping'
$mainMenu = $xml.SelectSingleNode('//*[@x:Name="StudioMainMenu"]',$ns)
Assert ($mainMenu.ParentNode.LocalName -eq 'ScrollViewer' -and $mainMenu.ParentNode.GetAttribute('Grid.Column') -eq '1') 'menu constrained to header center column, cannot overlap window buttons'
Assert ($mainMenu.ParentNode.GetAttribute('HorizontalScrollBarVisibility') -eq 'Auto') 'menu overflow remains accessible on narrow screens'
$previewInfo = $xml.SelectSingleNode('//*[@x:Name="StudioNativePreviewInfo"]',$ns)
Assert ($previewInfo.GetAttribute('Grid.Row') -eq '2') 'preview status label must occupy its own full-width row'
$previewView = $xml.SelectSingleNode('//*[@x:Name="StudioNativePreviewView"]',$ns)
$previewGrid = $previewView.SelectSingleNode('./*[local-name()="Grid"]')
Assert ($previewGrid.GetAttribute('RowDefinitions') -eq '*,Auto,Auto') 'preview content reserves a distinct status row'
foreach ($spec in @(@('StudioInkType',112),@('StudioBrushShape',112))) {
    $ctrl = $xml.SelectSingleNode("//*[@x:Name='$($spec[0])']",$ns)
    Assert ($null -ne $ctrl -and [int]$ctrl.GetAttribute('Width') -ge $spec[1]) "icon/text and dropdown arrow need adequate width: $($spec[0])"
}
$code = [IO.File]::ReadAllText((Join-Path $root 'Features/Studio/StudioProperties.cs'))
Assert ($code.Contains('Height=24,MinHeight=24')) 'generated timeline cells and layer labels override 32px global button minimum'
Assert (-not $code.Contains('Padding=new Thickness(0),Height=32,CornerRadius=new CornerRadius(0)')) 'timeline header no longer taller than the 26px grid row'
Write-Output "PASS: global style / fixed-size viewport / numeric template / $($shortButtons.Count) compact buttons / dynamic 24px timeline cells."
