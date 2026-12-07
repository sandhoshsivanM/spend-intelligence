using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.ML;
using SpendIntel.Core;

namespace SpendIntel.Tests;

/// <summary>
/// ML.NET's SSA forecaster calls Intel MKL. The NuGet package ships MKL for x64 only, and
/// bundles MKL's own dependency (Intel OpenMP, libiomp5) on Windows only. So the forecast runs
/// out of the box on Windows x64, on Linux or macOS x64 once libiomp5 is installed, and not at
/// all on ARM. Where it cannot run, these tests are reported as skipped, never silently passed.
/// CI runs on Windows x64, the same platform as the hosted app.
/// </summary>
public sealed class X64FactAttribute : FactAttribute
{
    public static bool Supported { get; } =
        RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
        (OperatingSystem.IsWindows() || NativeLibrary.TryLoad("libiomp5", out _));

    public X64FactAttribute()
    {
        if (!Supported) Skip = $"SSA forecasting needs Intel MKL and OpenMP ({RuntimeInformation.RuntimeIdentifier} does not have them).";
    }
}

/// <summary>Trains the real model once per test run, with the same code and seed the training console uses.</summary>
public sealed class TrainedModelFixture : IDisposable
{
    public const int Seed = 42;

    public TrainedModelFixture()
    {
        var ml = new MLContext(Seed);
        var trained = ModelTrainer.Train(ml, Seed);
        Directory = Path.Combine(Path.GetTempPath(), "spendintel-tests-" + Guid.NewGuid().ToString("N"));
        CategoryModel.Save(ml, trained, Directory);
        Report = trained.Report;
    }

    public string Directory { get; }
    public TrainingReport Report { get; }

    public void Dispose()
    {
        try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { }
    }
}

[CollectionDefinition(Name)]
public sealed class ModelCollection : ICollectionFixture<TrainedModelFixture>
{
    public const string Name = "trained model";
}

public sealed class ApiFactory(string modelDirectory, int requestsPerMinute = 10_000, int maxRows = 5000, int maxBodyBytes = 1_000_000)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production"); // test what ships: no developer exception pages
        builder.UseSetting("Model:Directory", modelDirectory);
        builder.UseSetting("Limits:RequestsPerMinute", requestsPerMinute.ToString());
        builder.UseSetting("Limits:MaxRows", maxRows.ToString());
        builder.UseSetting("Limits:MaxBodyBytes", maxBodyBytes.ToString());
    }
}
