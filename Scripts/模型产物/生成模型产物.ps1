#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Source = 'https://models.dev/api.json',
    [string]$Output = ''
)

$ErrorActionPreference = 'Stop'

function Convert-StatusText {
    param([string]$Value)

    return [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Value))
}

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$appDirectory = Join-Path $projectRoot 'Core\App'
$markers = @(Get-ChildItem -LiteralPath $appDirectory -Filter '*.csproj' -File | Where-Object { $_.Name -notlike '*_wpftmp.csproj' })

if ($markers.Count -ne 1) {
    Write-Host ((Convert-StatusText '5pyq5om+5YiwIHswfQ==') -f $appDirectory) -ForegroundColor Red
    Write-Host ((Convert-StatusText '5om+5Yiw55qEIGNzcHJvaiDmlofku7bvvJp7MH0=') -f ($markers.Name -join ', ')) -ForegroundColor Red
    Write-Host (Convert-StatusText '6ISa5pys5LiN5Zyo6aKE5pyf55uu5b2V77yM5bey5Lit5q2i') -ForegroundColor Red
    exit 1
}

if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $projectRoot 'Modules\Assistant\Models\Resources\Models.json'
}

$providers = @(
    'anthropic', 'openai', 'google', 'deepseek',
    'moonshotai', 'moonshotai-cn', 'zhipuai', 'zai',
    'alibaba', 'alibaba-cn', 'minimax', 'minimax-cn',
    'xai', 'volcengine', 'tencent-tokenhub'
)

function Get-IdWords {
    param([string]$Id)

    $value = $Id.Trim().ToLowerInvariant()
    $slash = $value.LastIndexOf('/')

    if ($slash -ge 0 -and ($value.Substring($slash + 1) -match '[a-z0-9]')) {
        $value = $value.Substring($slash + 1)
    }

    return @([regex]::Matches($value, '[a-z0-9]+') | ForEach-Object { $_.Value })
}

function Get-NormalizedId {
    param([string]$Id)

    $words = @(Get-IdWords -Id $Id)

    if ($words.Count -eq 0) {
        return $Id.Trim().ToLowerInvariant()
    }

    $kept = $words.Count

    while ($kept -gt 1) {
        $last = $words[$kept - 1]

        if ($last -match '^(free|thinking|instruct|fp8|int8|awq|bf16)$' -or $last -match '^\d{6,}$') {
            $kept--
            continue
        }

        break
    }

    return ($words[0..($kept - 1)] -join '-')
}

function Get-ReasoningDialect {
    param([string]$ProviderKey, [string]$Id)

    if ($ProviderKey -eq 'anthropic') {
        $family = 'claude'
        $effortMajor = 4
        $effortMinor = 6
    }
    elseif ($ProviderKey -eq 'google') {
        $family = 'gemini'
        $effortMajor = 3
        $effortMinor = 0
    }
    else {
        return ''
    }

    $words = @((Get-NormalizedId -Id $Id) -split '-')

    if ($words.Count -eq 0 -or $words[0] -ne $family) {
        return ''
    }

    for ($index = 1; $index -lt $words.Count; $index++) {
        $major = 0

        if (-not [int]::TryParse($words[$index], [ref]$major)) {
            continue
        }

        $minor = 0
        if ($index + 1 -lt $words.Count) {
            [void][int]::TryParse($words[$index + 1], [ref]$minor)
        }

        if ($major -gt $effortMajor -or ($major -eq $effortMajor -and $minor -ge $effortMinor)) {
            return 'Effort'
        }

        return 'Budget'
    }

    return ''
}

function Get-Kind {
    param([string]$Id, $Model)

    if ($Id -match 'embed') { return 'Embedding' }
    if (@($Model.modalities.output) -contains 'vector') { return 'Embedding' }

    return 'Chat'
}

function Test-Wanted {
    param([string]$Id, $Model, [string]$Kind)

    if ($Kind -eq 'Embedding') { return $true }
    if (-not (@($Model.modalities.output) -contains 'text')) { return $false }
    if ($Id -match 'tts|asr|realtime|live-translate|imagine|-image($|-)|video|lyria|veo') { return $false }

    return $true
}

function Get-Controls {
    param($Model)

    $list = New-Object System.Collections.Generic.List[object]

    foreach ($option in @($Model.reasoning_options)) {
        if ($null -eq $option) { continue }

        if ($option.type -eq 'effort') {
            $values = @(@($option.values) | Where-Object { $_ })
            if ($values.Count -gt 0) {
                $list.Add([ordered]@{ Kind = 'Effort'; Values = $values })
            }
        }
        elseif ($option.type -eq 'toggle') {
            $list.Add([ordered]@{ Kind = 'Toggle' })
        }
        elseif ($option.type -eq 'budget_tokens') {
            if ($null -ne $option.min) {
                $list.Add([ordered]@{ Kind = 'Budget'; Minimum = [int]$option.min })
            }
            else {
                $list.Add([ordered]@{ Kind = 'Budget' })
            }
        }
    }

    return , $list.ToArray()
}

function Get-ImageInput {
    param([string]$ProviderKey, [string]$Id, $Model, [string]$Kind)

    if ($Kind -ne 'Chat' -or $null -eq $Model.modalities.input) { return $null }

    $inputFacts = [ordered]@{
        Vision = @($Model.modalities.input) -contains 'image'
        Context = [int]$Model.limit.context
    }
    if ($Model.limit.input -gt 0) { $inputFacts.MaxInput = [int]$Model.limit.input }
    if (-not $inputFacts.Vision) { return $inputFacts }

    if ($ProviderKey -eq 'alibaba-cn' -and $Id -cmatch '^qwen(?:3-vl-(?:plus|30b-a3b|235b-a22b)|3\.[567]-(?:plus|flash)|3\.8-flash)$') {
        $inputFacts.Meter = 'Grid32'
    }
    elseif ($ProviderKey -eq 'volcengine' -and $Id -cmatch '^doubao-seed-2-(?:0-(?:pro|mini|lite)|1-(?:pro|turbo))-\d{6}$') {
        $inputFacts.Meter = 'UpperBound'
        $inputFacts.Tokens = 1280
    }

    return $inputFacts
}

function Test-Fast {
    param($Model)

    if ($null -eq $Model.experimental) { return $false }
    if ($null -eq $Model.experimental.modes) { return $false }

    return ($Model.experimental.modes.PSObject.Properties.Name -contains 'fast')
}

Write-Host ((Convert-StatusText '5ouJ5Y+W5LiK5ri477yaezB9') -f $Source)
$raw = Invoke-WebRequest -Uri $Source -UseBasicParsing -TimeoutSec 180
$catalog = $raw.Content | ConvertFrom-Json

$facts = @{}
$order = New-Object System.Collections.Generic.List[string]
$providerBuckets = New-Object System.Collections.Generic.List[object]
$skipped = 0

foreach ($providerKey in $providers) {
    if (-not ($catalog.PSObject.Properties.Name -contains $providerKey)) {
        Write-Warning ((Convert-StatusText '5LiK5ri45rKh5pyJ6L+Z5LiA5a6277yM6Lez6L+H77yaezB9') -f $providerKey)
        continue
    }

    $served = New-Object System.Collections.Generic.List[object]

    foreach ($id in $catalog.$providerKey.models.PSObject.Properties.Name) {
        $model = $catalog.$providerKey.models.$id

        if ($null -eq $model.limit.context -or $null -eq $model.limit.output) {
            $skipped++
            continue
        }

        $kind = Get-Kind -Id $id -Model $model

        if (-not (Test-Wanted -Id $id -Model $model -Kind $kind)) { continue }

        $normalized = Get-NormalizedId -Id $id
        $reasoning = $model.reasoning -eq $true
        $dialect = if ($reasoning) { Get-ReasoningDialect -ProviderKey $providerKey -Id $id } else { '' }

        $served.Add(@{
            Id = $id
            Key = $normalized
            Reasoning = $reasoning
            Controls = (Get-Controls -Model $model)
            Dialect = $dialect
            ReasoningField = [string]$model.interleaved.field
            Status = [string]$model.status
            Fast = (Test-Fast -Model $model)
            ImageInput = (Get-ImageInput -ProviderKey $providerKey -Id $id -Model $model -Kind $kind)
        })

        $vision = @($model.modalities.input) -contains 'image'
        $tools = $model.tool_call -eq $true
        $structured = $model.structured_output -eq $true

        if ($null -eq $model.temperature) { $temperature = 'Unknown' }
        elseif ($model.temperature -eq $true) { $temperature = 'Yes' }
        else { $temperature = 'No' }

        $context = [int]$model.limit.context
        $maxOutput = [int]$model.limit.output
        $maxInput = 0
        if ($null -ne $model.limit.input) { $maxInput = [int]$model.limit.input }

        if ($facts.ContainsKey($normalized)) {
            $existing = $facts[$normalized]

            if ($context -gt $existing.Context) { $existing.Context = $context }
            if ($maxOutput -gt $existing.MaxOutput) { $existing.MaxOutput = $maxOutput }
            if ($maxInput -gt $existing.MaxInput) { $existing.MaxInput = $maxInput }
            if ($vision) { $existing.Vision = $true }
            if ($tools) { $existing.Tools = $true }
            if ($structured) { $existing.Structured = $true }
            if ($temperature -eq 'No') { $existing.Temperature = 'No' }
            elseif ($existing.Temperature -eq 'Unknown' -and $temperature -eq 'Yes') { $existing.Temperature = 'Yes' }

            continue
        }

        $facts[$normalized] = @{
            Kind = $kind
            Context = $context
            MaxInput = $maxInput
            MaxOutput = $maxOutput
            Temperature = $temperature
            Tools = $tools
            Structured = $structured
            Vision = $vision
        }

        $order.Add($normalized)
    }

    $fastCount = @($served | Where-Object { $_.Fast }).Count

    $providerBuckets.Add(@{ Key = $providerKey; Models = $served })

    if ($fastCount -gt 0) {
        Write-Host ((Convert-StatusText 'ICB7MCwtMTh9IHsxfSDmnaHvvIhGYXN0IHsyfSDmnaHvvIk=') -f $providerKey, $served.Count, $fastCount)
    }
    else {
        Write-Host ((Convert-StatusText 'ICB7MCwtMTh9IHsxfSDmnaE=') -f $providerKey, $served.Count)
    }
}

$resolved = [System.IO.Path]::GetFullPath($Output)
$previousKeys = @()
if (Test-Path -LiteralPath $resolved) {
    $previous = Get-Content -LiteralPath $resolved -Raw | ConvertFrom-Json
    $previousKeys = @($previous.Models | ForEach-Object { $_.Key })
}

$builder = New-Object System.Text.StringBuilder
[void]$builder.AppendLine('{')
[void]$builder.AppendLine(('  "Generated": "{0}",' -f (Get-Date).ToString('yyyy-MM-dd')))
[void]$builder.AppendLine('  "Source": "models.dev api.json (MIT)",')
[void]$builder.AppendLine('  "Models": [')

for ($index = 0; $index -lt $order.Count; $index++) {
    $key = $order[$index]
    $fact = $facts[$key]

    $row = [ordered]@{
        Key = $key
        Kind = $fact.Kind
        Context = $fact.Context
        MaxInput = $fact.MaxInput
        MaxOutput = $fact.MaxOutput
        Temperature = $fact.Temperature
        Tools = $fact.Tools
        Structured = $fact.Structured
        Vision = $fact.Vision
    }

    $comma = ''
    if ($index -lt $order.Count - 1) { $comma = ',' }

    [void]$builder.AppendLine('    ' + ($row | ConvertTo-Json -Depth 4 -Compress) + $comma)
}

[void]$builder.AppendLine('  ],')
[void]$builder.AppendLine('  "Providers": [')

for ($index = 0; $index -lt $providerBuckets.Count; $index++) {
    $bucket = $providerBuckets[$index]
    [void]$builder.AppendLine(('    {{ "Key": "{0}", "Models": [' -f $bucket.Key))

    $served = $bucket.Models.ToArray()

    for ($inner = 0; $inner -lt $served.Count; $inner++) {
        $entry = $served[$inner]

        $row = [ordered]@{ Id = $entry.Id }
        if ($entry.Key -ne $entry.Id) { $row.Add('Key', $entry.Key) }
        if ($entry.Reasoning) { $row.Add('Reasoning', $true) }
        if ($entry.Controls.Count -gt 0) { $row.Add('Controls', $entry.Controls) }
        if (-not [string]::IsNullOrWhiteSpace($entry.Dialect)) { $row.Add('Dialect', $entry.Dialect) }
        if (-not [string]::IsNullOrWhiteSpace($entry.ReasoningField)) { $row.Add('ReasoningField', $entry.ReasoningField) }
        if (-not [string]::IsNullOrWhiteSpace($entry.Status)) { $row.Add('Status', $entry.Status) }
        if ($entry.Fast) { $row.Add('Fast', $true) }
        if ($null -ne $entry.ImageInput) { $row.Add('ImageInput', $entry.ImageInput) }

        $comma = ''
        if ($inner -lt $served.Count - 1) { $comma = ',' }

        [void]$builder.AppendLine('      ' + ($row | ConvertTo-Json -Depth 5 -Compress) + $comma)
    }

    $comma = ''
    if ($index -lt $providerBuckets.Count - 1) { $comma = ',' }

    [void]$builder.AppendLine('    ] }' + $comma)
}

[void]$builder.AppendLine('  ]')
[void]$builder.Append('}')

$json = $builder.ToString()
[System.IO.File]::WriteAllText($resolved, $json, (New-Object System.Text.UTF8Encoding($false)))

$currentKeys = $order.ToArray()
$lost = @($previousKeys | Where-Object { $currentKeys -notcontains $_ })
$added = @($currentKeys | Where-Object { $previousKeys -notcontains $_ })

Write-Host ''
Write-Host ((Convert-StatusText '5Lqn54mp77yaezB9') -f $resolved)
Write-Host ((Convert-StatusText '5qih5Z6LIHswfSDooYzvvIzljoLllYYgezF9IOWutu+8jOi3s+i/h+iEj+aVsOaNriB7Mn0g5p2h77yMezM6TjF9IEtC') -f $currentKeys.Count, $providerBuckets.Count, $skipped, ($json.Length / 1KB))

if ($added.Count -gt 0) {
    Write-Host ((Convert-StatusText '5paw5aKeIHswfSDkuKrvvJp7MX0=') -f $added.Count, (($added | Select-Object -First 12) -join ', '))
}

if ($lost.Count -gt 0) {
    Write-Warning ((Convert-StatusText '5LiK5LiA54mI5pyJ44CB6L+Z5LiA54mI5rKh5pyJ55qEIHswfSDkuKrvvJp7MX0=') -f $lost.Count, (($lost | Select-Object -First 12) -join ', '))
}
