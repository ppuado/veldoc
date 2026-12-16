# Setup.ps1

The source file `FileSetup.ps1` is designed to set up a repository for inventory data. It performs the following steps:

1. Sets the error action preference to stop, which means that any errors encountered during the script execution will cause the script to terminate.
2. Retrieves the full path of the root directory where the inventory data will be stored. This is done by using the `Get-Item` cmdlet with the `-LiteralPath` parameter and specifying the path relative to the script's location (`$PSScriptRoot\Sample\Inventory`).
3. Invokes the `Register-Repository.ps1` script with the retrieved root directory path and sets the repository name to 'Inventory'. The `-CreateDocs` parameter is used to create documentation files for the repository.
4. Outputs the full path of the root directory.

Usage:
To use this script, you would typically run it from the command line in PowerShell. For example:
```powershell
.\FileSetup.ps1
```
This would execute the script and set up the inventory repository at the specified path.
