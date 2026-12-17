[Source: VSCode/Build.ps1](../VSCode/Build.ps1)

**Source type:** PowerShell script

# VSCode/Build.ps1

## Purpose

The `VSCode/Build.ps1` PowerShell script is designed to build and package a Visual Studio Code extension into a .vsix format. This involves compiling the extension code, embedding metadata and manifest files within a ZIP archive, and ensuring compatibility by including various assets such as JavaScript files and icons.

## Usage Example

Assuming you want to build your extension named `MyAwesomeExtension`, here is how you would execute the script:

```powershell
PS C:\path\to\myextension> .\VSCode\Build.ps1
```

This command will perform the following steps:

1. Set `$ErrorActionPreference` to `'Stop'` to halt execution on errors.
2. Create a binary directory (`bin`) under the parent directory of the script's location.
3. Publish the project located at `Bridge/Bridge.csproj` in release mode to the binary directory.
4. If the publishing fails (checked via `$LASTEXITCODE`), raise an exception indicating the failure.
5. Load the `package.json` file from the parent directory and parse it to JSON.
6. Generate a manifest XML string containing metadata about the extension.
7. Create a `.vsix` manifest file encapsulating the extension information and other supporting files like JavaScript modules and images.
8. Package all necessary components together inside a ZIP file adhering to the .vsix specification.
9. Output the final packaged extension file name to the console.

The resulting `.vsix` file can be distributed or published to the Visual Studio Code marketplace.

Note: Before running the script, ensure that the prerequisites like having dotnet CLI installed and the target project's reference to Microsoft.VisualStudio.CodeEngine API is set correctly. Additionally, check the presence and correctness of referenced files before executing the script to avoid missing file-related exceptions.
