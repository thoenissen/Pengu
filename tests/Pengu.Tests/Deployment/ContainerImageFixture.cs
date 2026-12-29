using Docker.DotNet;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using DotNet.Testcontainers.Networks;

using Npgsql;

using Pengu.Tests.Infrastructure.Database;

using Testcontainers.PostgreSql;

namespace Pengu.Tests.Deployment;

/// <summary>
/// Builds the Docker image from the repository's Dockerfile and runs it as a container next to an empty database
/// </summary>
public sealed class ContainerImageFixture : IAsyncLifetime
{
    #region Constants

    /// <summary>
    /// Version passed to the image build
    /// </summary>
    public const string Version = "1.2.3";

    /// <summary>
    /// Source revision passed to the image build
    /// </summary>
    public const string Revision = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>
    /// Port the application listens on inside the container
    /// </summary>
    public const int HttpPort = 8080;

    /// <summary>
    /// Name of the database container in the network
    /// </summary>
    private const string DatabaseHost = "database";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Network that connects the application with its database
    /// </summary>
    private readonly INetwork _network;

    /// <summary>
    /// Container running the database
    /// </summary>
    private readonly PostgreSqlContainer _database;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ContainerImageFixture"/> class
    /// </summary>
    public ContainerImageFixture()
    {
        Image = new ImageFromDockerfileBuilder().WithDockerfileDirectory(FindRepositoryRoot())
                                                .WithDockerfile("Dockerfile")
                                                .WithBuildArgument("VERSION", Version)
                                                .WithBuildArgument("REVISION", Revision)
                                                .Build();

        _network = new NetworkBuilder().Build();

        _database = new PostgreSqlBuilder(PostgresFixture.Image).WithNetwork(_network)
                                                                .WithNetworkAliases(DatabaseHost)
                                                                .Build();

        var connectionString = new NpgsqlConnectionStringBuilder
                               {
                                   Host = DatabaseHost,
                                   Database = "pengu",
                                   Username = PostgreSqlBuilder.DefaultUsername,
                                   Password = PostgreSqlBuilder.DefaultPassword
                               }.ConnectionString;

        Container = new ContainerBuilder(Image).WithNetwork(_network)
                                               .WithEnvironment("ConnectionStrings__Database", connectionString)
                                               .WithEnvironment("Discord__Token", "placeholder")
                                               .WithEnvironment("Discord__ServerId", "1")
                                               .WithEnvironment("Discord__ClientSecret", "placeholder")
                                               .WithPortBinding(HttpPort, true)
                                               .WithWaitStrategy(Wait.ForUnixContainer()
                                                                     .UntilHttpRequestIsSucceeded(request => request.ForPort(HttpPort)
                                                                                                                    .ForPath("/health")))
                                               .Build();
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// Image built from the repository's Dockerfile
    /// </summary>
    public IFutureDockerImage Image { get; }

    /// <summary>
    /// Container running the image
    /// </summary>
    public IContainer Container { get; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Creates a client for the Docker endpoint that runs the container
    /// </summary>
    /// <returns>Docker client</returns>
    public DockerClient CreateDockerClient()
    {
        return TestcontainersSettings.OS.DockerEndpointAuthConfig.GetDockerClientBuilder(Guid.Empty).Build();
    }

    /// <summary>
    /// Finds the repository root, which contains the Dockerfile and the solution file
    /// </summary>
    /// <returns>Absolute path of the repository root</returns>
    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Pengu.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("The repository root containing Pengu.slnx could not be found.");
    }

    #endregion // Methods

    #region IAsyncLifetime

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        await Image.CreateAsync(TestContext.Current.CancellationToken);
        await _database.StartAsync(TestContext.Current.CancellationToken);
        await Container.StartAsync(TestContext.Current.CancellationToken);
    }

    #endregion // IAsyncLifetime

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Container.DisposeAsync();
        await _database.DisposeAsync();
        await _network.DisposeAsync();
        await Image.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}