param([string] $ToolsJar)

& "$PSScriptRoot/../Scripts/Check-TlaModel.ps1" -ModelDirectory $PSScriptRoot -ToolsJar $ToolsJar -Configurations ([ordered]@{
    Ordered = $null
    OnlyFirstPage = 'PublishedImagesAvailable'
    CollectBeforeCommit = 'PublishedImagesAvailable'
    SkipCollection = 'RetiredImagesCollected'
})
