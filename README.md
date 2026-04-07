# ZipDemo (SharpZipLib)

Small console app showing how to **zip a folder** and **unzip a zip file** with a **password** using **SharpZipLib**.

## Requirements

- Visual Studio (recommended) to build the `.NET Framework 4.8.1` project (`ZipDemo.csproj`).
- NuGet package: `SharpZipLib` (already referenced via `packages.config`).

## Usage

### Zip a folder (password-protected)

```powershell
ZipDemo.exe zip <sourceFolder> <zipFilePath> <password> [--aes[=128|192|256]] [--overwrite]
```

Examples:

```powershell
.\bin\Release\ZipDemo.exe zip .\input .\demo.zip "p@ssw0rd" --overwrite
.\bin\Release\ZipDemo.exe zip .\input .\demo-aes.zip "p@ssw0rd" --aes=256 --overwrite
```

Notes:
- Without `--aes`, SharpZipLib uses classic ZipCrypto encryption (legacy).
- With `--aes`, entries are AES-encrypted (recommended).

### Unzip a file (password-protected)

```powershell
ZipDemo.exe unzip <zipFilePath> <destinationFolder> <password> [--overwrite]
```

Example:

```powershell
.\bin\Release\ZipDemo.exe unzip .\demo.zip .\out "p@ssw0rd" --overwrite
```

## Implementation

Entry point and logic live in `Program.cs`.

## Security note

Passing passwords on the command line can leak into shell history/process lists. For real apps, prefer prompting for the password (masked) or using a secure secret store.
