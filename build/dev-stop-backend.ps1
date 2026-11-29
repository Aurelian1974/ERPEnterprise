#Requires -Version 7.4
& "$PSScriptRoot/dev-services.ps1" -Action Stop -Target Worker
& "$PSScriptRoot/dev-services.ps1" -Action Stop -Target Backend
