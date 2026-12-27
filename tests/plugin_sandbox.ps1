# Requires Python websocket-client. Only run against a fresh test profile.
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
if(Test-Path 'F:/Rust/YeGuoRustBuild/dev-sandbox/App/UserData/Settings/backend-plugins.json'){throw 'existing plugin settings, stopping'}
$app='F:/Rust/YeGuoRustBuild/dev-sandbox/App/YeGuo.P.exe'
$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS='--remote-debugging-port=9397'
foreach ($phase in 1..3) {
if(Get-Process YeGuo.P -ErrorAction SilentlyContinue){throw 'busy'}
if([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port -contains 9397){throw 'port in use'}
$p=Start-Process -FilePath $app -WorkingDirectory (Split-Path $app) -WindowStyle Hidden -PassThru
$p.Id
$env:TEST_PHASE=$phase
@'
import os
phase=int(os.environ['TEST_PHASE'])
import json,time,urllib.request,websocket
opener=urllib.request.build_opener(urllib.request.ProxyHandler({}))
for i in range(80):
 try:
  url=next(t['webSocketDebuggerUrl'] for t in json.load(opener.open('http://127.0.0.1:9397/json/list',timeout=1)) if t['type']=='page' and 'tauri.localhost' in t['url'])
  break
 except Exception:time.sleep(.25)
else:raise RuntimeError('no local app webview')
w=websocket.create_connection(url,suppress_origin=True,timeout=45)
time.sleep(1)
s=open('tests/plugin_sandbox.js',encoding='utf8').read().replace('PHASE',str(phase))
w.send(json.dumps(dict(id=1,method='Runtime.evaluate',params=dict(expression=s,returnByValue=True,awaitPromise=True))))
while True:
 a=json.loads(w.recv())
 if a.get('id')==1:
  if 'exceptionDetails' in a['result']:raise RuntimeError(a['result']['result'])
  print(a['result']['result']['value']);break
w.close()
'@ | python -
$rc=$LASTEXITCODE
$p.CloseMainWindow()
if(!$p.WaitForExit(5000) -or $rc){throw "failed phase $phase"}
Start-Sleep -Milliseconds 600
}
$file='F:/Rust/YeGuoRustBuild/dev-sandbox/App/UserData/Settings/backend-plugins.json'
$data=Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
if($data.schema -eq 1 -and ($data.states.psobject.Properties.Name -join ',') -eq 'diy,export,favorites,light,resources,sets,studio,themes,wardrobe' -and ($data.states.psobject.Properties.Value -notcontains $false)){Remove-Item -LiteralPath $file} else {throw 'unexpected settings, leaving file untouched'}
