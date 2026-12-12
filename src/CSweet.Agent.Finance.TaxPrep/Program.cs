using CSweet.Agent.Finance.TaxPrep;
using CSweet.Agent.SDK;
using Microsoft.Extensions.Hosting;

if (args.Contains("--self-test"))
{
    var manifest = await AgentManifestLoader.LoadAsync(Path.Combine(AppContext.BaseDirectory, "csweet-plugin.json"), default);
    var agent = new TaxPreparer();
    return manifest.Id == agent.AgentId && manifest.Version == agent.Version && Library.Authorities.Count == 57 ? 0 : 1;
}
var builder = Host.CreateApplicationBuilder(args);
builder.AddCSweetAgent<TaxPreparer>();
await builder.Build().RunAsync();
return 0;
