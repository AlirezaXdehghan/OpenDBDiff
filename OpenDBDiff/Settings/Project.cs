using LiteDB;
using OpenDBDiff.Abstractions.Schema.Model;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace OpenDBDiff.Settings
{
    public class Project
    {
        private const string settingsFile = "settings.liteDb";
        private static bool showErrors;

        public enum ProjectType
        {
            SQLServer = 1
        }

        public string ConnectionStringDestination { get; set; }

        public string ConnectionStringSource { get; set; }

        public Guid Id { get; set; }

        public bool IsLastConfiguration { get; set; }

        /// <summary>
        /// The live options; not stored directly. <see cref="Upsert"/> writes them into <see cref="SerializedOptions"/>,
        /// which the project handler turns back into options (see IProjectHandler.DeserializeProjectOptions).
        /// </summary>
        [BsonIgnore] public IOption Options { get; set; }

        /// <summary>
        /// The options as produced by <see cref="IOption.Serialize"/>; null for records saved before options were persisted.
        /// </summary>
        public string SerializedOptions { get; set; }

        public string ProjectName { get; set; }

        public DateTime SavedDateTime { get; private set; }

        public ProjectType Type { get; set; }

        private static string SettingsFilePath
        {
            get
            {
                var userLocalAppDataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), nameof(OpenDBDiff));
                if (!Directory.Exists(userLocalAppDataDirectory)) Directory.CreateDirectory(userLocalAppDataDirectory);

                return Path.Combine(userLocalAppDataDirectory, settingsFile);
            }
        }

        public static int Delete(Guid id)
        {
            using (var db = GetDatabase())
            {
                var projects = db.GetCollection<Project>("projects");
                return projects.DeleteMany(p => p.Id == id);
            }
        }

        public static IEnumerable<Project> GetAll()
        {
            using (var db = GetDatabase())
            {
                return db.GetCollection<Project>("projects").FindAll().ToArray();
            }
        }

        public static Project GetLastConfiguration()
        {
            using (var db = GetDatabase())
            {
                var projects = db.GetCollection<Project>("projects");
                return projects.Query()
                    .Where(p => p.IsLastConfiguration)
                    .OrderBy(p => p.ProjectName)
                    .FirstOrDefault();
            }
        }

        public static void SaveLastConfiguration(String connectionStringSource, String connectionStringDestination, IOption options)
        {
            var last = GetOrCreateLastConfiguration();
            if (last == null) return;

            last.ConnectionStringSource = connectionStringSource;
            last.ConnectionStringDestination = connectionStringDestination;
            last.Options = options;
            Upsert(last);
        }

        /// <summary>
        /// Remembers the options alone (e.g. when the Options dialog is confirmed), keeping the stored connections.
        /// </summary>
        public static void SaveLastConfigurationOptions(IOption options)
        {
            var last = GetOrCreateLastConfiguration();
            if (last == null) return;

            last.Options = options;
            Upsert(last);
        }

        private static Project GetOrCreateLastConfiguration()
        {
            try
            {
                return GetLastConfiguration() ?? new Project
                {
                    Id = Guid.NewGuid(),
                    ProjectName = "LastConfiguration",
                    Type = ProjectType.SQLServer,
                    IsLastConfiguration = true
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine(@"OpenDBDiff\settings.liteDb read last configuration: {0}", ex);
                return null;
            }
        }

        public static bool Upsert(Project item)
        {
            try
            {
                item.SerializeOptions();
                using (var db = GetDatabase())
                {
                    var projects = db.GetCollection<Project>("projects");
                    item.SavedDateTime = DateTime.Now;
                    return projects.Upsert(item);
                }
            }
            catch (Exception ex)
            {
                if (showErrors)
                    showErrors = MessageBox.Show($"{ex.Message}\n\nDo you want to see further errors?\n\n{ex.ToString()}", "Project error", MessageBoxButtons.YesNo, MessageBoxIcon.Error) == DialogResult.Yes;

                return false;
            }
        }

        private void SerializeOptions()
        {
            // A record loaded from the database has no live Options: keep what it already stores.
            if (Options == null) return;

            try
            {
                SerializedOptions = Options.Serialize();
            }
            catch (Exception ex)
            {
                Console.WriteLine(@"OpenDBDiff\settings.liteDb serialize options: {0}", ex);
            }
        }

        internal static ProjectDb GetDatabase() => new ProjectDb(SettingsFilePath);
    }

    // Naively use Windows CurrentUser DPAPI with race conditions instead of building a UI for a LiteDB encryption password
    internal class ProjectDb : IDisposable
    {
        LiteDatabase db;
        string file;

        internal ProjectDb(string file)
        {
            this.file = file;
            if (File.Exists(file))
            {
                try
                {
                    System.IO.File.WriteAllBytes(file,
                        System.Security.Cryptography.ProtectedData.Unprotect(
                            System.IO.File.ReadAllBytes(file), null, 0));
                }
                catch (Exception _)
                {
                    Console.WriteLine(@"OpenDBDiff\settings.liteDb unprotect: {0}", _); // Expected once
                }
            }

            try
            {
                db = new LiteDatabase(file);
            }
            catch (Exception _)
            {
                Console.WriteLine(@"OpenDBDiff\settings.liteDb open: {0}", _);
                try
                {
                    File.Delete(file); // the Android ~Froyo method of fixing SQL db issues
                }
                catch (Exception __)
                {
                    Console.WriteLine(@"OpenDBDiff\settings.liteDb reset: {0}", __);
                }

                db = new LiteDatabase(file);
            }
        }

        internal ILiteCollection<T> GetCollection<T>(string name) => db.GetCollection<T>(name);

        public void Dispose()
        {
            lock (typeof(ProjectDb))
            {
                if (db != null)
                {
                    try
                    {
                        db.Dispose();
                        db = null;
                    }
                    catch (Exception _)
                    {
                        Console.WriteLine(@"OpenDBDiff\settings.liteDb close: {0}", _);
                    }

                    if (db == null)
                    {
                        try
                        {
                            System.IO.File.WriteAllBytes(file,
                                System.Security.Cryptography.ProtectedData.Protect(
                                    System.IO.File.ReadAllBytes(file), null, 0));
                        }
                        catch (Exception _)
                        {
                            Console.WriteLine(@"OpenDBDiff\settings.liteDb protect: {0}", _);
                        }
                    }
                }
            }
        }
    }
}
