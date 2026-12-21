#!/bin/bash
set -eu
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=$(mktemp -d "${AUDIT_TMP:-/workspace/scratch}/run.XXXXXX")
cd "$work"
cp "$root"/Assets/Combat/P3{Save*,Workshop*,Wave*,Progress}.cs .
cp "$root"/Assets/Tests/PlayMode/P3{Save,Workshop,WaveRun}Tests.cs .
sed -n '1,3p;5,7p;45,74p' "$root/Assets/Combat/P3Rating.cs" > Frozen.cs
echo '}' >> Frozen.cs
cp "$here/probes.txt" Program.cs
cp "${NUNIT:-/workspace/scratch/lib/netstandard2.0/nunit.framework.dll}" .
cat > check.csproj <<'XML'
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup><Reference Include="nunit.framework"><HintPath>nunit.framework.dll</HintPath></Reference></ItemGroup></Project>
XML
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet --version
dotnet run -c Release
