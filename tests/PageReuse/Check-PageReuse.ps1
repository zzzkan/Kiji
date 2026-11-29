param([string] $ToolsJar)

& "$PSScriptRoot/../Scripts/Check-TlaModel.ps1" -ModelDirectory $PSScriptRoot -ToolsJar $ToolsJar -Configurations ([ordered]@{
    Checked = $null
    IgnoreFingerprint = 'PublishedPageMatchesFreshRender'
    AcceptUnknown = 'CarriedDependencyIsKnown'
    TrustCachedHtml = 'PublishedPageMatchesFreshRender'
    SkipInputVerification = 'PublishedPageMatchesFreshRender'
})
