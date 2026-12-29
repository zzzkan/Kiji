using System.Diagnostics.CodeAnalysis;
using Kiji.Paths;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Kiji.Hosting;

internal sealed record SiteRunSettings(bool Publishing, string EnvironmentName)
{
    private const string EnvironmentNameVariable = "DOTNET_ENVIRONMENT";

    [SuppressMessage("ApiDesign", "RS0030", Justification = "Reads only --environment, as WebApplicationBuilder does.")]
    internal static SiteRunSettings FromExecutionContext(IConfiguration hostConfiguration,
        SiteRuntimeMetadata runtimeMetadata, string[] args)
    {
        var publishing = !string.IsNullOrWhiteSpace(runtimeMetadata.OutputPath);
        var environmentName = hostConfiguration[EnvironmentNameVariable];
        if (!publishing && string.IsNullOrWhiteSpace(environmentName))
        {
            environmentName = hostConfiguration["ASPNETCORE_ENVIRONMENT"];
        }
        if (!publishing && args.Length > 0)
        {
            using var commandLine = new ConfigurationManager();
            commandLine.AddCommandLine(args);
            environmentName = commandLine[HostDefaults.EnvironmentKey] ?? environmentName;
        }

        return new SiteRunSettings(
            publishing,
            !string.IsNullOrWhiteSpace(environmentName) ? environmentName
                : publishing ? Environments.Production : Environments.Development);
    }
}
