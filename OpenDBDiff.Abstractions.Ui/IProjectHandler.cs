using OpenDBDiff.Abstractions.Schema.Model;

namespace OpenDBDiff.Abstractions.Ui
{
    public interface IProjectHandler
    {
        IFront CreateSourceSelector();
        IFront CreateDestinationSelector();
        string GetSourceConnectionString();
        string GetDestinationConnectionString();
        string GetSourceServerName();
        string GetSourceDatabaseName();
        string GetDestinationServerName();
        OptionControl CreateOptionControl();
        string GetDestinationDatabaseName();

        IGenerator SetSourceGenerator(string connectionString, IOption options);
        IGenerator SetDestinationGenerator(string connectionString, IOption options);
        IDatabaseComparer GetDatabaseComparer();
        IOption GetDefaultProjectOptions();
        /// <summary>
        /// Restores options produced by <see cref="IOption.Serialize"/>; returns defaults for
        /// null, empty or unreadable input instead of throwing.
        /// </summary>
        IOption DeserializeProjectOptions(string serializedOptions);
        string GetScriptLanguage();
        void Unload();
    }
}
