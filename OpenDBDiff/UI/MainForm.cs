using DiffPlex;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;
using Essy.Tools.InputBox;
using OpenDBDiff.Abstractions.Schema;
using OpenDBDiff.Abstractions.Schema.Misc;
using OpenDBDiff.Abstractions.Schema.Model;
using OpenDBDiff.Abstractions.Ui;
using OpenDBDiff.Extensions;
using OpenDBDiff.Settings;
using OpenDBDiff.SqlServer.Schema.Model.Util;
using ScintillaNET;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace OpenDBDiff.UI
{
    public partial class MainForm : Form
    {
        private Project ActiveProject;
        private IFront LeftDatabaseSelector;
        private IFront RightDatabaseSelector;
        private IOption Options;
        private List<ISchemaBase> _selectedSchemas = new List<ISchemaBase>();

        private List<IProjectHandler> ProjectHandlers = new List<IProjectHandler>();
        private IProjectHandler ProjectSelectorHandler;

        public MainForm()
        {
            InitializeComponent();

            // Not in the designer: setting these while the SplitContainer still has its default 150px width throws
            splitSchema.Panel1MinSize = 150;
            splitSchema.Panel2MinSize = 200;

            this.Text = string.Concat(nameof(OpenDBDiff), " v", Assembly.GetExecutingAssembly().GetName().Version.ToString());
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            // Restore after the form has its final (maximized) size, so the saved distance isn't clamped
            var distance = UiSettings.Load().SchemaSplitterDistance;
            var max = splitSchema.Width - splitSchema.SplitterWidth - splitSchema.Panel2MinSize;
            if (distance >= splitSchema.Panel1MinSize && distance <= max)
                splitSchema.SplitterDistance = distance;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;

            var settings = UiSettings.Load();
            settings.SchemaSplitterDistance = splitSchema.SplitterDistance;
            settings.Save();
        }

        private void StartComparison()
        {
            ProgressForm progress = null;
            string errorLocation = null;
            try
            {
                if ((!String.IsNullOrEmpty(ProjectSelectorHandler.GetSourceDatabaseName()) &&
                     (!String.IsNullOrEmpty(ProjectSelectorHandler.GetDestinationDatabaseName()))))
                {
                    Options = Options ?? this.ProjectSelectorHandler.GetDefaultProjectOptions();
                    var leftGenerator = this.ProjectSelectorHandler.SetSourceGenerator(LeftDatabaseSelector.ConnectionString, Options);
                    var rightGenerator = this.ProjectSelectorHandler.SetDestinationGenerator(RightDatabaseSelector.ConnectionString, Options);
                    IDatabaseComparer databaseComparer = this.ProjectSelectorHandler.GetDatabaseComparer();

                    var leftPair = new KeyValuePair<String, IGenerator>(LeftDatabaseSelector.ToString(), leftGenerator);
                    var rightPair = new KeyValuePair<String, IGenerator>(RightDatabaseSelector.ToString(), rightGenerator);

                    // The progress form will execute the comparer to generate action scripts to migrate the right to the left
                    // Hence, inside the ProgressForm and deeper, right is the origin and left is the destination
                    progress = new ProgressForm(rightPair, leftPair, databaseComparer);
                    progress.ShowDialog(this);
                    if (progress.Error != null)
                    {
                        throw new SchemaException(progress.Error.Message, progress.Error);
                    }

                    txtSyncScript.LexerName = this.ProjectSelectorHandler.GetScriptLanguage();
                    txtSyncScript.ReadOnly = false;
                    errorLocation = "Generating Synchronized Script";
                    txtSyncScript.Text = progress.Destination.ToSqlDiff(this._selectedSchemas).ToSQL();
                    txtSyncScript.ReadOnly = true;
                    txtSyncScript.SetMarginWidth();

                    // Notice again that left is destination, because we generated scripts to migrate the right database to the left.
                    schemaTreeView1.LeftDatabase = progress.Destination;
                    schemaTreeView1.RightDatabase = progress.Origin;

                    schemaTreeView1.OnSelectItem += new SchemaTreeView.SchemaHandler(schemaTreeView1_OnSelectItem);
                    schemaTreeView1_OnSelectItem(schemaTreeView1.SelectedNode);
                    textBox1.Text = progress.Origin.ActionMessage.Message;

                    btnCopy.Enabled = true;
                    btnSaveAs.Enabled = true;
                    btnUpdateAll.Enabled = true;
                }
                else
                    MessageBox.Show(Owner, "Please select a valid connection string", "ERROR", MessageBoxButtons.OK,
                                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                if (errorLocation == null && progress != null)
                {
                    errorLocation = String.Format("{0} (while {1})", progress.ErrorLocation, progress.ErrorMostRecentProgress ?? "initializing");
                }

                throw new SchemaException("Error " + (errorLocation ?? " Comparing Databases"), ex);
            }
        }

        private void schemaTreeView1_OnSelectItem(string nodeFullName)
        {
            try
            {
                txtNewObject.ReadOnly = false;
                txtOldObject.ReadOnly = false;
                txtDiff.ReadOnly = false;

                txtNewObject.ClearAll();
                txtOldObject.ClearAll();
                txtDiff.ClearAll();

                if (string.IsNullOrEmpty(nodeFullName))
                    return;

                IDatabase database = (IDatabase)schemaTreeView1.LeftDatabase;

                ObjectStatus? status;

                status = database.Find(nodeFullName)?.Status;
                if (status.HasValue && status.Value != ObjectStatus.Drop)
                {
                    txtNewObject.Text = database.Find(nodeFullName).ToSql();
                    txtNewObject.SetMarginWidth();
                    if (database.Find(nodeFullName).Status == ObjectStatus.Original)
                    {
                        btnUpdate.Enabled = false;
                    }
                    else
                    {
                        btnUpdate.Enabled = true;
                    }
                    if (database.Find(nodeFullName).ObjectType == ObjectType.Table)
                    {
                        btnCompareTableData.Enabled = true;
                    }
                    else
                    {
                        btnCompareTableData.Enabled = false;
                    }
                }

                database = (IDatabase)schemaTreeView1.RightDatabase;
                status = database.Find(nodeFullName)?.Status;
                if (status.HasValue && status.Value != ObjectStatus.Create)
                {
                    txtOldObject.Text = database.Find(nodeFullName).ToSql();
                    txtOldObject.SetMarginWidth();
                }
                txtNewObject.ReadOnly = true;
                txtOldObject.ReadOnly = true;

                // The diff follows the comparison options: what they ignore is not marked as a change.
                bool ignoreComments, ignoreWhitespace, ignoreCase;
                GetDiffOptions(out ignoreComments, out ignoreWhitespace, out ignoreCase);
                var indexes = new List<int>[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
                var diffText = BuildDiffText(txtOldObject.Text, txtNewObject.Text, ignoreComments, ignoreWhitespace, ignoreCase, indexes);

                var markers = new Marker[] { txtDiff.Markers[0], txtDiff.Markers[1], txtDiff.Markers[2], txtDiff.Markers[3] };
                foreach (var marker in markers) marker.Symbol = MarkerSymbol.Background;
                markers[0].SetBackColor(Color.LightGreen); // Added
                markers[1].SetBackColor(Color.LightCyan); // Modified, new text
                markers[2].SetBackColor(Color.LightSalmon); // Deleted
                markers[3].SetBackColor(Color.PeachPuff); // Modified, old text

                txtDiff.Text = diffText;
                txtDiff.SetMarginWidth();
                for (var i = 0; i < 4; i++)
                {
                    foreach (var ind in indexes[i])
                    {
                        txtDiff.Lines[ind].MarkerAdd(i);
                    }
                }
            }
            finally
            {
                txtNewObject.ReadOnly = true;
                txtOldObject.ReadOnly = true;
                txtDiff.ReadOnly = true;
            }
        }

        /// <summary>
        /// Builds the text of the Diff tab. <paramref name="indexes"/> receives the line numbers to highlight:
        /// added, modified (new text), deleted, modified (old text).
        /// </summary>
        internal static string BuildDiffText(string oldText, string newText, bool ignoreComments, bool ignoreWhitespace, bool ignoreCase, List<int>[] indexes)
        {
            var oldLines = SqlDiffLines.Split(oldText, ignoreComments, ignoreWhitespace, ignoreCase);
            var newLines = SqlDiffLines.Split(newText, ignoreComments, ignoreWhitespace, ignoreCase);
            var oldSignificant = Enumerable.Range(0, oldLines.Count).Where(l => oldLines[l].IsSignificant).ToList();
            var newSignificant = Enumerable.Range(0, newLines.Count).Where(l => newLines[l].IsSignificant).ToList();

            var diff = (new SideBySideDiffBuilder(new Differ())).BuildDiffModel(
                string.Join("\n", oldSignificant.Select(l => oldLines[l].Key)),
                string.Join("\n", newSignificant.Select(l => newLines[l].Key)));

            var sb = new StringBuilder();
            var index = 0;
            var nextNewLine = 0;
            // Writes the new-side lines up to (not including) a given line as plain context;
            // these are the ones the options ignore, such as comments and blank lines.
            Action<int> writeIgnoredLinesBefore = upTo =>
            {
                for (; nextNewLine < upTo && nextNewLine < newLines.Count; nextNewLine++)
                {
                    sb.AppendLine("  " + newLines[nextNewLine].Text);
                    index++;
                }
            };
            Func<DiffPiece, List<int>, int> originalLine = (piece, significant) =>
                piece != null && piece.Position.HasValue && piece.Position.Value >= 1 && piece.Position.Value <= significant.Count
                    ? significant[piece.Position.Value - 1]
                    : -1;

            for (var i = 0; i < Math.Max(diff.NewText.Lines.Count, diff.OldText.Lines.Count); i++)
            {
                var newPiece = i < diff.NewText.Lines.Count ? diff.NewText.Lines[i] : null;
                var oldPiece = i < diff.OldText.Lines.Count ? diff.OldText.Lines[i] : null;
                var newIndex = originalLine(newPiece, newSignificant);
                var oldIndex = originalLine(oldPiece, oldSignificant);
                var type = oldPiece != null ? oldPiece.Type : ChangeType.Imaginary;

                if (newIndex >= 0)
                {
                    writeIgnoredLinesBefore(newIndex);
                    nextNewLine = newIndex + 1;
                }

                if (type == ChangeType.Deleted && oldIndex >= 0)
                {
                    sb.AppendLine("- " + oldLines[oldIndex].Text);
                    indexes[2].Add(index++);
                }
                else if (type == ChangeType.Modified && oldIndex >= 0 && newIndex >= 0)
                {
                    sb.AppendLine("* " + newLines[newIndex].Text);
                    indexes[1].Add(index++);
                    sb.AppendLine("* " + oldLines[oldIndex].Text);
                    indexes[3].Add(index++);
                }
                else if (type == ChangeType.Imaginary && newIndex >= 0)
                {
                    sb.AppendLine("+ " + newLines[newIndex].Text);
                    indexes[0].Add(index++);
                }
                else if (newIndex >= 0)
                {
                    sb.AppendLine("  " + newLines[newIndex].Text);
                    index++;
                }
            }
            writeIgnoredLinesBefore(newLines.Count);
            return sb.ToString();
        }

        /// <summary>
        /// Reads from the comparison options what the diff view should leave unmarked.
        /// </summary>
        private void GetDiffOptions(out bool ignoreComments, out bool ignoreWhitespace, out bool ignoreCase)
        {
            ignoreComments = ignoreWhitespace = ignoreCase = false;
            try
            {
                var comparison = Options?.Comparison?.GetOptions();
                if (comparison == null) return;

                string value;
                ignoreComments = comparison.TryGetValue("IgnoreCommentsInCode", out value) && bool.Parse(value);
                ignoreWhitespace = comparison.TryGetValue("IgnoreWhiteSpacesInCode", out value) && bool.Parse(value);
                // Letter case only joins in once the user has asked for noise to be left out.
                ignoreCase = (ignoreComments || ignoreWhitespace)
                    && comparison.TryGetValue("CaseSensityInCode", out value)
                    && string.Equals(value, "CaseInsensity", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("Reading diff options failed: " + ex);
            }
        }

        private void tabControl1_SelectedIndexChanged(object sender, EventArgs e)
        {
            // Refresh script when tab is shown
            if (tabControl1.SelectedIndex != 1)
            {
                return;
            }

            var db = schemaTreeView1.LeftDatabase as IDatabase;
            if (db != null)
            {
                this._selectedSchemas = this.schemaTreeView1.GetCheckedSchemas();
                this.txtSyncScript.ReadOnly = false;
                this.txtSyncScript.Text = db.ToSqlDiff(this._selectedSchemas).ToSQL();
                this.txtSyncScript.ReadOnly = true;
                txtSyncScript.SetMarginWidth();
            }
        }

        private void btnCompareTableData_Click(object sender, EventArgs e)
        {
            TreeView tree = (TreeView)schemaTreeView1.Controls.Find("treeView1", true)[0];
            ISchemaBase selected = (ISchemaBase)tree.SelectedNode.Tag;
            DataCompareForm dataCompare = new DataCompareForm(selected, LeftDatabaseSelector.ConnectionString, RightDatabaseSelector.ConnectionString);
            dataCompare.ShowDialog();
        }

        private void btnCompare_Click(object sender, EventArgs e)
        {
            string errorLocation = "Processing Compare";
            try
            {
                Cursor = Cursors.WaitCursor;
                _selectedSchemas = schemaTreeView1.GetCheckedSchemas();
                StartComparison();
                schemaTreeView1.SetCheckedSchemas(_selectedSchemas);
                errorLocation = "Saving Connections";
                Project.SaveLastConfiguration(LeftDatabaseSelector.ConnectionString, RightDatabaseSelector.ConnectionString, Options);
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                HandleException(errorLocation, ex);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void HandleException(string errorLocation, Exception ex)
        {
            var errorDialog = new ErrorForm(ex);
            errorDialog.ShowDialog(this);
        }

        private void UnloadProjectHandler()
        {
            if (ProjectSelectorHandler != null)
            {
                LeftDatabasePanel.Controls.Remove((Control)LeftDatabaseSelector);
                RightDatabasePanel.Controls.Remove((Control)RightDatabaseSelector);
                ProjectSelectorHandler.Unload();
                ProjectSelectorHandler = null;
            }
        }

        private void LoadProjectHandler(IProjectHandler projectHandler)
        {
            UnloadProjectHandler();
            ProjectSelectorHandler = projectHandler;
            LeftDatabaseSelector = ProjectSelectorHandler.CreateSourceSelector();
            RightDatabaseSelector = ProjectSelectorHandler.CreateDestinationSelector();
            LeftDatabasePanel.Controls.Add(LeftDatabaseSelector.Control);
            RightDatabasePanel.Controls.Add(RightDatabaseSelector.Control);
        }

        private void LoadProjectHandler<T>() where T : IProjectHandler, new()
        {
            var handler = new T();
            LoadProjectHandler(handler);
        }

        private void optSybase_CheckedChanged(object sender, EventArgs e)
        {
            /*if (optSybase.Checked)
            {
                this.mySqlConnectFront2 = new OpenDBDiff.Schema.Sybase.Front.AseConnectFront();
                this.mySqlConnectFront1 = new OpenDBDiff.Schema.Sybase.Front.AseConnectFront();
                this.mySqlConnectFront1.Location = new System.Drawing.Point(5, 19);
                this.mySqlConnectFront1.Name = "mySqlConnectFront1";
                this.mySqlConnectFront1.Size = new System.Drawing.Size(410, 214);
                this.mySqlConnectFront1.TabIndex = 10;
                this.mySqlConnectFront2.Location = new System.Drawing.Point(5, 19);
                this.mySqlConnectFront2.Name = "mySqlConnectFront2";
                this.mySqlConnectFront2.Size = new System.Drawing.Size(410, 214);
                this.mySqlConnectFront2.TabIndex = 10;
                this.mySqlConnectFront1.Visible = true;
                this.mySqlConnectFront2.Visible = true;
                this.groupBox3.Controls.Add((System.Windows.Forms.Control)this.mySqlConnectFront2);
                this.groupBox2.Controls.Add((System.Windows.Forms.Control)this.mySqlConnectFront1);
            }
            else
            {
                this.groupBox2.Controls.Remove((System.Windows.Forms.Control)this.mySqlConnectFront1);
                this.groupBox3.Controls.Remove((System.Windows.Forms.Control)this.mySqlConnectFront2);
            }*/
        }

        private void btnSaveAs_Click(object sender, EventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(saveFileDialog1.FileName) && !string.IsNullOrEmpty(Path.GetDirectoryName(saveFileDialog1.FileName)))
                {
                    saveFileDialog1.InitialDirectory = Path.GetDirectoryName(saveFileDialog1.FileName);
                    saveFileDialog1.FileName = Path.GetFileName(saveFileDialog1.FileName);
                }
                saveFileDialog1.ShowDialog(this);
                if (!String.IsNullOrEmpty(saveFileDialog1.FileName))
                {
                    var db = schemaTreeView1.LeftDatabase as IDatabase;
                    if (db != null)
                    {
                        using (StreamWriter writer = new StreamWriter(saveFileDialog1.FileName, false))
                        {
                            this._selectedSchemas = this.schemaTreeView1.GetCheckedSchemas();
                            writer.Write(db.ToSqlDiff(this._selectedSchemas).ToSQL());
                            writer.Close();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                HandleException("Save Script As", ex);
            }
        }

        private void btnCopy_Click(object sender, EventArgs e)
        {
            try
            {
                System.Windows.Forms.Clipboard.SetText(txtSyncScript.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show("An error ocurred while trying to copying the text to the clipboard");
                Trace.WriteLine("ERROR: +" + ex.Message);
            }
        }

        private void btnUpdate_Click(object sender, EventArgs e)
        {
            TreeView tree = (TreeView)schemaTreeView1.Controls.Find("treeView1", true)[0];
            TreeNode dbArm = tree.Nodes[0];
            var sb = new StringBuilder();

            foreach (TreeNode node in dbArm.Nodes)
            {
                if (node.Nodes.Count != 0)
                {
                    foreach (TreeNode subnode in node.Nodes)
                    {
                        if (subnode.Checked)
                        {
                            //ISchemaBase selected = (ISchemaBase)tree.SelectedNode.Tag;
                            ISchemaBase selected = (ISchemaBase)subnode.Tag;

                            IDatabase database = (IDatabase)schemaTreeView1.LeftDatabase;

                            if (database.Find(selected.FullName) != null)
                            {
                                switch (selected.ObjectType)
                                {
                                    case ObjectType.Table:
                                        {
                                            switch (selected.Status)
                                            {
                                                case ObjectStatus.Create: sb.Append(Updater.createNew(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.Alter: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.AlterWhitespace: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                default: sb.AppendLine($"Nothing could be found to do for table '{selected.Name}'"); break;
                                            }
                                        }
                                        break;

                                    case ObjectType.StoredProcedure:
                                        {
                                            switch (selected.Status)
                                            {
                                                case ObjectStatus.Create: sb.Append(Updater.createNew(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.Alter: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.AlterWhitespace: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                default: sb.AppendLine($"Nothing could be found to do for stored procedure '{selected.Name}'"); break;
                                            }
                                        }
                                        break;

                                    case ObjectType.Function:
                                        {
                                            switch (selected.Status)
                                            {
                                                case ObjectStatus.Create: sb.Append(Updater.createNew(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.Alter: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.AlterWhitespace: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.Alter | ObjectStatus.AlterBody: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                default: sb.AppendLine($"Nothing could be found to do for function '{selected.Name}'"); break;
                                            }
                                        }
                                        break;

                                    case ObjectType.View:
                                        {
                                            switch (selected.Status)
                                            {
                                                case ObjectStatus.Create: sb.Append(Updater.createNew(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.Alter: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.AlterWhitespace: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                case ObjectStatus.Alter | ObjectStatus.AlterBody: sb.Append(Updater.alter(selected, RightDatabaseSelector.ConnectionString)); break;
                                                default: sb.AppendLine($"Nothing could be found to do for view '{selected.Name}'"); break;
                                            }
                                        }
                                        break;

                                    default:
                                        {
                                            switch (selected.Status)
                                            {
                                                case ObjectStatus.Create: sb.Append(Updater.addNew(selected, RightDatabaseSelector.ConnectionString)); break;
                                                default: sb.AppendLine($"Nothing could be found to do for '{selected.Name}'"); break;
                                            }
                                        }
                                        break;
                                }
                            }
                        }
                    }
                }
            }

            if (sb.Length == 0)
                MessageBox.Show(this, "All successful.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(this, sb.ToString(), "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);

            if (Options.Comparison.ReloadComparisonOnUpdate)
            {
                StartComparison();
            }

            btnUpdate.Enabled = false;
        }

        private void btnUpdateAll_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("Are you sure you want to update all?", "Confirm update", MessageBoxButtons.OKCancel) == DialogResult.OK)
            {
                TreeView tree = (TreeView)schemaTreeView1.Controls.Find("treeView1", true)[0];
                TreeNode database = tree.Nodes[0];
                var sb = new StringBuilder();
                foreach (TreeNode tn in database.Nodes)
                {
                    foreach (TreeNode inner in tn.Nodes)
                    {
                        if (inner.Tag != null)
                        {
                            ISchemaBase item = (ISchemaBase)inner.Tag;
                            switch (item.Status)
                            {
                                case ObjectStatus.Create: sb.Append(Updater.createNew(item, RightDatabaseSelector.ConnectionString)); break;
                                case ObjectStatus.Alter: sb.Append(Updater.alter(item, RightDatabaseSelector.ConnectionString)); break;
                            }
                        }
                    }
                }

                if (sb.Length == 0)
                    MessageBox.Show(this, "Update successful.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    MessageBox.Show(this, sb.ToString(), "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);

                StartComparison();
            }
        }

        private void btnOptions_Click(object sender, EventArgs e)
        {
            Options = Options ?? ProjectSelectorHandler.GetDefaultProjectOptions();
            OptionForm form = new OptionForm(this.ProjectSelectorHandler, Options);
            form.OptionSaved += new OptionControl.OptionEventHandler((option) =>
            {
                Options = option;
                Project.SaveLastConfigurationOptions(Options);
            });
            form.ShowDialog(this);
        }

        /// <summary>
        /// Turns stored options back into live ones; any failure yields the defaults so a bad record never breaks the app.
        /// </summary>
        private IOption RestoreOptions(string serializedOptions)
        {
            if (ProjectSelectorHandler == null)
                return Options;

            try
            {
                var restored = ProjectSelectorHandler.DeserializeProjectOptions(serializedOptions);
                if (restored != null)
                    return restored;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("Restoring options failed: " + ex);
            }
            return ProjectSelectorHandler.GetDefaultProjectOptions();
        }

        private void LoadProjectHandlers()
        {
            ProjectHandlers.Clear();
            toolProjectTypes.Items.Clear();

            ProjectHandlers.Add(new SqlServer.Ui.SQLServerProjectHandler());
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            LoadProjectHandlers();
            foreach (var projectHandler in ProjectHandlers)
            {
                toolProjectTypes.Items.Add(projectHandler);
            }

            if (toolProjectTypes.SelectedItem == null && toolProjectTypes.Items.Count > 0)
            {
                toolProjectTypes.SelectedIndex = 0;
            }

            var LastConfiguration = Project.GetLastConfiguration();
            if (LastConfiguration != null)
            {
                // The record can exist without connections when only the options were saved.
                if (LeftDatabaseSelector != null && LastConfiguration.ConnectionStringSource != null)
                    LeftDatabaseSelector.ConnectionString = LastConfiguration.ConnectionStringSource;
                if (RightDatabaseSelector != null && LastConfiguration.ConnectionStringDestination != null)
                    RightDatabaseSelector.ConnectionString = LastConfiguration.ConnectionStringDestination;

                Options = RestoreOptions(LastConfiguration.SerializedOptions);
            }

            txtNewObject.LexerName = "sql";
            txtNewObject.ReadOnly = false;
            txtOldObject.LexerName = "sql";
            txtOldObject.ReadOnly = false;
            txtDiff.LexerName = "sql";
            txtDiff.ReadOnly = false;
            txtDiff.Margins[0].Width = 20;

            Scintilla[] scintillaControls = new Scintilla[] { txtNewObject, txtOldObject, txtDiff, txtSyncScript };
            foreach (var scintilla in scintillaControls)
            {
                scintilla.InitializeScintillaControls();
            }
            txtSyncScript.Text = "";
            txtSyncScript.SetMarginWidth();
        }

        private void btnSaveProject_Click(object sender, EventArgs e)
        {
            try
            {
                Options = Options ?? ProjectSelectorHandler.GetDefaultProjectOptions();
                if (ActiveProject == null)
                {
                    ActiveProject = new Project
                    {
                        ConnectionStringSource = ProjectSelectorHandler.GetSourceConnectionString(),
                        ConnectionStringDestination = ProjectSelectorHandler.GetDestinationConnectionString(),
                        ProjectName = String.Format(
                            "[{0}].[{1}] - [{2}].[{3}]",
                            ProjectSelectorHandler.GetSourceServerName(),
                            ProjectSelectorHandler.GetSourceDatabaseName(),
                            ProjectSelectorHandler.GetDestinationServerName(),
                            ProjectSelectorHandler.GetDestinationDatabaseName()
                        ),
                        Type = Project.ProjectType.SQLServer
                    };

                    var newProjectName = InputBox.ShowInputBox("Enter the project name.", ActiveProject.ProjectName.Trim(), false)?.Trim();

                    if (string.IsNullOrWhiteSpace(newProjectName))
                        return;

                    ActiveProject.ProjectName = newProjectName;
                }
                // Re-saving an open project stores the options currently in effect.
                ActiveProject.Options = Options;
                Project.Upsert(ActiveProject);
            }
            catch (Exception ex)
            {
                HandleException("Saving Project", ex);
            }
        }

        private void btnProject_Click(object sender, EventArgs e)
        {
            try
            {
                var projects = Project.GetAll();
                if (projects.Any())
                {
                    var form = new ListProjectsForm(projects);
                    form.OnSelect += new ListProjectHandler(form_OnSelect);
                    form.OnDelete += new ListProjectHandler(form_OnDelete);
                    form.OnRename += new ListProjectHandler(form_OnRename);
                    form.ShowDialog(this);
                }
                else
                    MessageBox.Show(this, "There are currently no saved projects.", "Projects", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                HandleException("Opening Project", ex);
            }
        }

        private void form_OnRename(Project itemSelected)
        {
            try
            {
                Project.Upsert(itemSelected);
            }
            catch (Exception ex)
            {
                HandleException("Renaming Project", ex);
            }
        }

        private void form_OnDelete(Project itemSelected)
        {
            try
            {
                Project.Delete(itemSelected.Id);
                if ((ActiveProject?.Id).HasValue && ActiveProject.Id == itemSelected.Id)
                {
                    ActiveProject = null;
                    LeftDatabaseSelector.ConnectionString = "";
                    RightDatabaseSelector.ConnectionString = "";
                }
            }
            catch (Exception ex)
            {
                HandleException("Deleting Project", ex);
            }
        }

        private void form_OnSelect(Project itemSelected)
        {
            try
            {
                if (itemSelected != null)
                {
                    ActiveProject = itemSelected;
                    LeftDatabaseSelector.ConnectionString = itemSelected.ConnectionStringSource;
                    RightDatabaseSelector.ConnectionString = itemSelected.ConnectionStringDestination;

                    // Projects saved before options were persisted carry none: keep the options in effect.
                    if (!string.IsNullOrEmpty(itemSelected.SerializedOptions))
                        Options = RestoreOptions(itemSelected.SerializedOptions);
                    itemSelected.Options = Options;
                }
            }
            catch (Exception ex)
            {
                HandleException("Selecting Project", ex);
            }
        }

        private void btnNewProject_Click(object sender, EventArgs e)
        {
            LeftDatabaseSelector.ConnectionString = "";
            RightDatabaseSelector.ConnectionString = "";
            ActiveProject = null;
        }

        private void toolProjectTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            UnloadProjectHandler();
            if (toolProjectTypes.SelectedItem != null)
            {
                var handler = toolProjectTypes.SelectedItem as IProjectHandler;
                LoadProjectHandler(handler);
            }
        }

        private void SwapButton_Click(object sender, EventArgs e)
        {
            var temp = RightDatabaseSelector.Clone() as IFront;
            RightDatabaseSelector.SetSettingsFrom(LeftDatabaseSelector);
            LeftDatabaseSelector.SetSettingsFrom(temp);
        }
    }
}
