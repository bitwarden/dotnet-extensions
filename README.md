# Bitwarden .NET Extensions

Shared .NET libraries and extensions for Bitwarden's server-oriented projects. This repository provides reusable SDK components, authentication, configuration management, feature flag systems, and more for .NET applications.

## Install the .NET SDK

`global.json` pins the exact .NET SDK version this repository builds with, and CI uses the same file. Use [dotnetup](https://learn.microsoft.com/dotnet/core/tools/dotnetup/) to install it. dotnetup is in public preview. For Windows, see [Get started with dotnetup](https://learn.microsoft.com/dotnet/core/tools/dotnetup/getting-started).

```bash
# Install dotnetup (macOS or Linux)
curl -fsSL https://aka.ms/dotnetup/get-dotnetup.sh | bash
dotnetup init

# From the repository root, install the SDK that global.json asks for
dotnetup sdk install
```

dotnetup reads `global.json` and tracks it, so run `dotnetup sdk install` again whenever its SDK version changes.

A new SDK can change the implicit `Microsoft.NET.ILLink.Tasks` reference in the lock files, which fails CI's locked restore. When you change the SDK version, run `dotnet restore --force-evaluate` and commit the updated `packages.lock.json` files.

## Getting Started

```bash
# Build the solution
dotnet build

# Run tests
dotnet test

# Pack a specific package
dotnet pack extensions/Bitwarden.Core/src/Bitwarden.Core.csproj
```

## Repository Structure

```
dotnet-extensions/
├── extensions/                          # All extension packages
│   ├── Bitwarden.Core/                 # Library containing basic authentication and crypto to get the .NET configuration provider working
│   ├── Bitwarden.Extensions.Configuration/  # .NET Configuration provider using Secrets Manager
│   ├── Bitwarden.Server.Sdk/           # Main Server SDK (MSBuild SDK package)
│   └── Bitwarden.Server.Sdk.*/         # SDK components
├── docs/                               # Documentation
└── bitwarden-dotnet.sln               # Main solution file
```
