#!/bin/sh
# Only setup can run a fix. Pass commands as arguments, never as shell input.
mode=${1:-doctor}
failed=0
has() { command -v "$1" >/dev/null 2>&1; }

offer() {
    printf '    %s\n' "$*"
    [ "$mode" = setup ] || return 1
    printf '    Run this command? [y/N] '
    read -r answer || return 1
    case "$answer" in
        y|Y|yes|YES) "$@" ;;
        *) return 1 ;;
    esac
}

os=$(uname -s)
case "$os" in
    Darwin)
        sdk='brew install --cask dotnet-sdk@10'
        runtime='brew install --cask docker-desktop'
        start='open -a Docker'
        ;;
    Linux)
        start='sudo systemctl start docker'
        if has apt-get; then
            sdk='sudo apt-get install dotnet-sdk-10.0'
            runtime='sudo apt-get install docker.io'
        elif has dnf; then
            sdk='sudo dnf install dotnet-sdk-10.0'
            runtime='sudo dnf install podman'
        fi
        ;;
    MINGW*|MSYS*|CYGWIN*)
        sdk='winget install --id Microsoft.DotNet.SDK.10 --exact'
        runtime='winget install --id Docker.DockerDesktop --exact'
        start='Start Docker Desktop from the Start menu'
        ;;
esac

# Split only the fixed command strings above. Package repositories vary by OS.
install_package() {
    if [ -n "$1" ]; then
        if [ "$os" = Darwin ] && ! has brew; then
            echo "    Install Homebrew first from https://brew.sh, then run: $1"
            return 1
        fi
        # shellcheck disable=SC2086
        offer $1 && return 0
    fi
    printf '    Installation guide: %s\n' "$2"
    return 1
}

sdk_ready() { dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; }
cert_ready() { dotnet dev-certs https --check --trust >/dev/null 2>&1; }
aspire_ready() { aspire --version 2>/dev/null | grep -q '^17\.'; }
runtime_ready() { docker info >/dev/null 2>&1 || podman info >/dev/null 2>&1; }

echo "Checking Rupiq prerequisites ($os)"
if ! sdk_ready; then
    echo '[!] .NET 10 SDK missing'
    install_package "${sdk:-}" https://dotnet.microsoft.com/download/dotnet/10.0
fi
if sdk_ready; then
    echo '[OK] .NET 10 SDK'
    if ! cert_ready; then
        echo '[!] Local HTTPS certificate missing or untrusted'
        offer dotnet dev-certs https --trust
    fi
    if cert_ready; then
        echo '[OK] Trusted HTTPS development certificate'
    else
        failed=1
    fi
else
    echo '    HTTPS check skipped until the SDK is available.'
    failed=1
fi

if ! aspire_ready; then
    echo '[!] Aspire CLI 17 missing or incompatible'
    if ! sdk_ready; then
        echo '    After installing the SDK: dotnet tool install --global Aspire.Cli --version 17.0.2'
    elif has aspire; then
        echo '    Check the active version with aspire --version. For an older global .NET tool, run:'
        echo '    dotnet tool update --global Aspire.Cli --version 17.0.2'
    else
        offer dotnet tool install --global Aspire.Cli --version 17.0.2
    fi
    if aspire_ready; then
        echo '[OK] Aspire CLI 17'
    else
        echo '    Check your global .NET tools directory on PATH and reopen your terminal.'
        echo '    https://aspire.dev/get-started/install-cli/'
        failed=1
    fi
else
    echo '[OK] Aspire CLI 17'
fi

if ! has docker && ! has podman; then
    echo '[!] Container runtime missing'
    install_package "${runtime:-}" https://docs.docker.com/get-started/get-docker/
fi
if runtime_ready; then
    echo '[OK] Container runtime reachable'
else
    failed=1
    if has podman && ! has docker; then
        echo '[!] Check podman info. For a stopped Podman VM, run podman machine start.'
    else
        printf '[!] Start the container runtime and check docker info.\n    %s\n' "${start:-Start your Docker engine}"
        if has colima; then echo '    For Colima, run colima start.'; fi
    fi
fi

if [ "$failed" = 0 ]; then
    echo 'All prerequisites passed.'
else
    echo 'Resolve the checks above and rerun make doctor.'
fi
exit "$failed"
