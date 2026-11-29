param([string] $ToolsJar)

& "$PSScriptRoot/../Scripts/Check-TlaModel.ps1" -ModelDirectory $PSScriptRoot -ToolsJar $ToolsJar -Configurations ([ordered]@{
    Ordered = $null
    EarlyPublish = 'ManifestPointsToCompleteBundle'
    EarlyCollect = 'ManifestPointsToCompleteBundle'
    NoLease = 'OneWriter'
    RewriteUnchanged = 'ReuseKeepsPublication'
    SkipStampWrite = 'ReuseKeepsPublication'
    LockByExistence = 'RetryCanAdvance'
})
