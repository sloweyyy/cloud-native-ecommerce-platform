Param(
    [parameter(Mandatory=$false)][string]$appName="eshopping"
    )

# Public address of the sign-in provider. The four services do not start without it.
if (-not $env:OIDC_AUTHORITY) {
    throw "Set OIDC_AUTHORITY, for example https://login.example.com/realms/ecommerce"
}

function Install-Chart  {
    Param([string]$chart, [string]$initialOptions)
    $options=$initialOptions

    $cmd = "helm install $appName-$chart $chart $options"
    Write-Host "Helm Command: $cmd" -ForegroundColor Gray
    Invoke-Expression $cmd
}


Write-Host "Installation using Helm started" -ForegroundColor Green

$infras = ("basketdb", "catalogdb", "discountdb", "elasticsearch", "kibana", "orderdb", "rabbitmq")
$apis = ("basket","catalog", "ordering", "discount")
$gateways = ("ocelotapigw")


foreach ($infra in $infras) {
    Write-Host "Installing: $infra" -ForegroundColor Green
    Write-Host "$infra"
    Install-Chart $infra
}

foreach ($api in $apis) {
    Write-Host "Installing: $api" -ForegroundColor Green
    Install-Chart $api "--set-string authentication.authority=$env:OIDC_AUTHORITY"
}

foreach ($gateway in $gateways) {
    Write-Host "Installing: $gateway" -ForegroundColor Green
    Install-Chart $gateway
}

Write-Host "helm charts installed." -ForegroundColor Green