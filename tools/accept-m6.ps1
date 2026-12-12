param(
    [Parameter(Mandatory = $true)]
    [string] $Godot,
    [switch] $LaunchButtonsOnly
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$godotExe = (Resolve-Path -LiteralPath $Godot).Path
$runRoot = Join-Path $repo ("output/m6-acceptance-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $runRoot | Out-Null

function Invoke-GodotGate([string] $Name, [string[]] $GameArgs, [string] $Expected) {
    $log = Join-Path $runRoot "$Name.log"
    & $godotExe --headless --path (Join-Path $repo 'Game') -- @GameArgs 2>&1 |
        Tee-Object -FilePath $log | Out-Host
    if ($LASTEXITCODE -ne 0 -or -not (Select-String -LiteralPath $log -SimpleMatch $Expected -Quiet)) {
        throw "M6 acceptance failed: $Name ($log)"
    }
}

$earthPad = @('--body=earth', '--fresh', '--view=site', '--region=591169675262427135',
    '--hex=0', '--place=0,0,landing_pad', '--place=2,0,solar_array_small',
    '--smoke-lunar-seed=4936132332124662788')
$frames = @('--frame-budget=20', '--frames=30')
$successWindow = @('--advance=1849', '--smoke-lunar-coast=1.3497928385277778')

Push-Location $repo
try {
    $orbitalSlot = Join-Path $runRoot 'orbital-button'
    Invoke-GodotGate 'orbital-button' ($earthPad + "--save=$orbitalSlot" + @('--advance=673',
        '--grant-test-launcher=quick-orbit', '--smoke-launch-click=orbital') + $frames) 'launch button smoke: orbital achieved and reloaded'

    $verticalSlot = Join-Path $runRoot 'vertical-button'
    Invoke-GodotGate 'vertical-button' ($earthPad + "--save=$verticalSlot" + @('--place=3,-2,engine_factory',
        '--place=0,2,solar_array_small', '--advance=673', '--factory-tool=xlr11_rmi6000c4',
        '--factory-queue=xlr11_rmi6000c4', '--factory-work=12', '--rocket-assemble=xlr11_rmi6000c4',
        '--smoke-launch-click=vertical') + $frames) 'launch button smoke: vertical flight and reloaded'

    if ($LaunchButtonsOnly) {
        Write-Output "Both launch button checks passed. Logs and test slots: $runRoot"
        return
    }

    foreach ($goal in @('Flyby', 'Orbit', 'Landing')) {
        $slot = Join-Path $runRoot $goal
        $setup = if ($goal -eq 'Landing') {
            @('--grant-test-launcher=lunar-landing', '--smoke-lunar-hex=867eb5727ffffff', '--smoke-lunar-altitude=100')
        } else {
            @('--grant-test-launcher=lunar-orbiter')
        }
        $outcome = if ($goal -eq 'Landing') { 'Landed' } else { $goal }
        Invoke-GodotGate $goal ($earthPad + "--save=$slot" + $successWindow + $setup +
            "--smoke-lunar-click=$goal" + $frames) "lunar click smoke: $outcome saved and reloaded"
    }

    $failedSlot = Join-Path $runRoot 'no-transfer'
    Invoke-GodotGate 'no-transfer' ($earthPad + "--save=$failedSlot" + @('--advance=673',
        '--grant-test-launcher=lunar-orbiter', '--smoke-lunar-click', '--smoke-lunar-expected=NoTransfer') + $frames) 'lunar click smoke: NoTransfer saved and reloaded'

    $missSlot = Join-Path $runRoot 'miss'
    Invoke-GodotGate 'miss' ($earthPad + "--save=$missSlot" + @('--advance=1849', '--grant-test-launcher=lunar-landing',
        '--smoke-lunar-click=Landing', '--smoke-lunar-hex=867eb5727ffffff', '--smoke-lunar-altitude=100',
        '--smoke-lunar-coast=0.9816675189444445', '--smoke-lunar-expected=Miss') + $frames) 'lunar click smoke: Miss saved and reloaded'

    $waitSlot = Join-Path $runRoot 'pending-decision'
    Invoke-GodotGate 'pending-decision' ($earthPad + "--save=$waitSlot" + @('--advance=673',
        '--grant-test-launcher=lunar-orbiter', '--smoke-lunar-click', '--smoke-lunar-wait')) 'lunar wait smoke: pending decision preserved clock and launcher'

    $landingSlot = Join-Path $runRoot 'Landing'
    $state = (Get-Content -Raw -LiteralPath (Join-Path $landingSlot 'campaign.json') | ConvertFrom-Json).state
    $rover = $state.lunarFlights[-1].id
    $moonMeta = Join-Path $landingSlot ('bodies/' + $state.generationId.Replace('-', '') + '/moon/campaign.json')
    Invoke-GodotGate 'rover-dispatch' (@('--body=moon', "--save=$landingSlot", '--view=site',
        '--region=592200673571897343', '--hex=179',
        "--dispatch=$rover,592200673571897343,605711406418886655", '--advance=24') + $frames) '1 rover(s) arrived'
    Invoke-GodotGate 'rover-reload' (@('--body=moon', "--save=$landingSlot",
        '--view=site', '--region=592200673571897343', '--hex=179') + $frames) 'campaign: loaded'
    $fleet = (Get-Content -Raw -LiteralPath $moonMeta | ConvertFrom-Json).rovers
    $found = @($fleet | Where-Object { $_.id -eq $rover })
    if ($found.Count -ne 1 -or [string]$found[0].locationHex -ne '605711406418886655') {
        throw 'Landed rover position or identity did not survive reload.'
    }

    $factorySlot = Join-Path $runRoot 'factory'
    $factorySite = @('--body=earth', "--save=$factorySlot", '--view=site', '--region=590500691156402175', '--hex=61')
    Invoke-GodotGate 'factory-queue' ($factorySite + @('--fresh', '--place=0,0,engine_factory',
        '--place=1,0,solar_array_small', '--advance=24', '--factory-tool=xlr11_rmi6000c4',
        '--factory-queue=xlr11_rmi6000c4', '--factory-work=6') + $frames) 'queued=1 inventory=none'
    Invoke-GodotGate 'factory-resume' ($factorySite + @('--factories', '--factory-work=6') + $frames) 'queued=0 inventory=xlr11_rmi6000c4:1'
    Invoke-GodotGate 'factory-assembly' ($factorySite + @('--rockets',
        '--rocket-assemble=xlr11_rmi6000c4') + $frames) 'rockets: total=1 ready=1'

    Invoke-GodotGate 'mars' (@('--body=mars', '--nosave', '--orbit-map') + $frames) 'orbit map: body=mars'
    Write-Output "M6 Godot acceptance passed. Logs and test slots: $runRoot"
}
finally {
    Pop-Location
}
