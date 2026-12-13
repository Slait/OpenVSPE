﻿# ===================================================================
# OpenVSPE - Reinicia o Spooler do Windows com força e limpa a fila de impressão.
# Se o Spooler não parar, fecha spoolsv.exe à força. Também fecha os
# PrintIsolationHost.exe (drivers), que podem ficar presos na porta USB.
# Roda como SYSTEM pela tarefa agendada \OpenVSPE\ReiniciarSpooler,
# disparada pelo motor do OpenVSPE quando a fila trava e reimprimir não resolveu.
# O motor reenvia sozinho os impressos que estavam na fila.
# ===================================================================
$pasta = Join-Path $env:ProgramData 'OpenVSPE'
$log = Join-Path $pasta 'logs\spooler-recuperacao.txt'
$fim = Join-Path $pasta 'spooler-fim.txt'
New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null

function Log($msg) {
    try {
        if ((Test-Path $log) -and (Get-Item $log).Length -gt 1MB) { Remove-Item $log -Force }
        "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $msg" | Add-Content -Path $log -Encoding UTF8
    } catch { }
}

function EsperarStatus($status, $segundos) {
    try {
        (Get-Service -Name Spooler).WaitForStatus($status, [TimeSpan]::FromSeconds($segundos))
        return $true
    } catch {
        return $false
    }
}

try {
    Log 'Reiniciando o Spooler (modo forte)...'

    # 1. Pede para parar normalmente.
    try { Stop-Service -Name Spooler -Force -NoWait -ErrorAction Stop } catch { Log "Stop-Service: $_" }
    $parou = EsperarStatus 'Stopped' 20

    # 2. Não parou: fecha o Spooler à força.
    if (-not $parou) {
        Log 'O Spooler não parou em 20 s. Fechando spoolsv.exe à força.'
        Get-Process -Name spoolsv -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        $parou = EsperarStatus 'Stopped' 15
    }

    # 3. Fecha os processos dos drivers de impressora que sobraram.
    $hosts = @(Get-Process -Name PrintIsolationHost -ErrorAction SilentlyContinue)
    if ($hosts.Count -gt 0) {
        $hosts | Stop-Process -Force -ErrorAction SilentlyContinue
        Log "Fechado(s) $($hosts.Count) PrintIsolationHost.exe."
    }
    if (-not $parou) { throw 'o Spooler não parou nem fechando à força' }

    # 4. Limpa a fila. Tenta algumas vezes porque um arquivo pode demorar a ser liberado.
    $fila = Join-Path $env:SystemRoot 'System32\spool\PRINTERS'
    $total = @(Get-ChildItem -Path $fila -File -ErrorAction SilentlyContinue).Count
    for ($i = 0; $i -lt 5; $i++) {
        $restantes = @(Get-ChildItem -Path $fila -File -ErrorAction SilentlyContinue)
        if ($restantes.Count -eq 0) { break }
        $restantes | Remove-Item -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 1
    }
    $sobrou = @(Get-ChildItem -Path $fila -File -ErrorAction SilentlyContinue).Count
    Log "Fila limpa ($total arquivo(s), sobrou $sobrou)."

    # 5. Liga de novo (tenta duas vezes).
    for ($i = 0; $i -lt 2; $i++) {
        try { Start-Service -Name Spooler -ErrorAction Stop } catch { Log "Start-Service: $_" }
        if (EsperarStatus 'Running' 30) { break }
    }
    if ((Get-Service -Name Spooler).Status -ne 'Running') { throw 'o Spooler não voltou a rodar' }

    Log 'Spooler reiniciado.'
    Set-Content -Path $fim -Value 'ok' -Encoding UTF8
    exit 0
}
catch {
    Log "Erro: $_"
    try { Start-Service -Name Spooler -ErrorAction SilentlyContinue } catch { }
    Set-Content -Path $fim -Value "erro: $_" -Encoding UTF8
    exit 1
}
