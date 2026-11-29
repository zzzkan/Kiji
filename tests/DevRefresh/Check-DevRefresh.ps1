param([string] $ToolsJar)
& "$PSScriptRoot/../Scripts/Check-TlaModel.ps1" -ModelDirectory $PSScriptRoot -ToolsJar $ToolsJar -Configurations ([ordered]@{
    Ordered = $null
    SkipSharedJoin = 'CleanupExcludesWriters'
    AdmitBeforeCleanup = 'CleanupExcludesWriters'
    WaitForSend = 'RefreshIndependentOfSend'
    DropRetry = 'ConnectedRequestCanRetry'
})
