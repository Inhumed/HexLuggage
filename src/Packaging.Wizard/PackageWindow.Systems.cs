using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>Hides what belongs to a deployment system that this person doesn't use.</summary>
    internal sealed partial class PackageWindow
    {
        /// <summary>The parts of the window that only make sense with one system.</summary>
        private static readonly Dictionary<string, string[]> SystemParts = new Dictionary<string, string[]>
        {
            [DeploymentSystems.Intune] = new[]
            {
                "IntuneButton", "TickedIntuneButton", "IntuneTriesHint", "IntuneSpaceHint"
            },
            [DeploymentSystems.Bmc] = new[]
            {
                "BmcButton", "TickedBmcButton", "RetryHoursPanel", "RetryDaysPanel", "TryAgainPanel", "RepairBmcHint",
                "SecretBmcHint", "DefaultsFoldersTab"
            }
        };
        private static readonly Dictionary<string, string> SystemColumns = new Dictionary<string, string>
        {
            ["Intune"] = DeploymentSystems.Intune, ["BMC"] = DeploymentSystems.Bmc, ["Checksum"] = DeploymentSystems.Bmc
        };

        private DeploymentSystems systems = DeploymentSystems.Every;
        // Every column of the checklist, also while some are hidden.
        private GridViewColumn[] checklistColumns;

        /// <summary>Reads which systems this person uses, and shows or hides their parts everywhere.</summary>
        private void ShowSystems()
        {
            // The settings page is the place that reports a damaged file.
            try { systems = DeploymentSystems.Read(settings); }
            catch (PackageException) { systems = DeploymentSystems.Every; }
            foreach (KeyValuePair<string, string[]> parts in SystemParts)
            {
                foreach (string name in parts.Value) { SetVisible(name, systems.Uses(parts.Key)); }
            }
            ShowChecklistSystems();
            ItemCollection onList = Find<ListView>("SavedList").ContextMenu.Items;
            onList.Clear();
            foreach (MenuEntry entry in packageMenu.Where(entry => entry.IsShown()))
            {
                onList.Add(entry.CreateControl(this));
            }
        }

        private void ShowChecklistSystems()
        {
            GridViewColumnCollection columns = ((GridView)Find<ListView>("Checklist").View).Columns;
            checklistColumns = checklistColumns ?? columns.ToArray();
            columns.Clear();
            foreach (GridViewColumn column in checklistColumns.Where(column =>
                !SystemColumns.TryGetValue((string)column.Header, out string system) || systems.Uses(system)))
            {
                columns.Add(column);
            }
            var choices = Find<ComboBox>("TickShowCombo");
            object chosen = choices.SelectedItem;
            string[] shown = ChecklistChoices.Keys.Where(name => (name != WithoutIntune || systems.UsesIntune)
                && (name != WithoutBmc || systems.UsesBmc)).ToArray();
            choices.ItemsSource = shown;
            choices.SelectedItem = shown.Contains(chosen) ? chosen : Everything;
        }

        /// <summary>What stays hidden is still kept in the template.</summary>
        private bool IsLineShown(TemplateLine line) => line.Key != "try-again" || systems.UsesBmc;

        /// <summary>Lists the systems that are part of the tool, each with a tick, as the plugins have.</summary>
        private void FillSystemList(Dictionary<string, string[]> described)
        {
            var list = Find<StackPanel>("SystemList");
            list.Children.Clear();
            foreach (KeyValuePair<string, string[]> system in described)
            {
                list.Children.Add(DrawSystem(system.Key, system.Value));
            }
        }

        /// <summary>What the tool makes for each system, and what it still needs for that.</summary>
        private static Dictionary<string, string[]> DescribeSystems(PackagesFolder folder)
        {
            IReadOnlyList<PackingTool> tools = PackingTool.List(folder);
            BmcSettings bmc = BmcSettings.Read(folder);
            return new Dictionary<string, string[]>
            {
                [DeploymentSystems.Intune] = new[]
                {
                    "Makes the .intunewin file and the settings for a published package.",
                    tools.Count == 0 ? "Still needed: a tool for packagers with " + PackingTool.ProgramName + ", from "
                        + PackingTool.Address
                        : "Ready. It uses " + string.Join(" or ", tools.Select(tool => tool.Name + " "
                            + tool.Version)) + "."
                },
                [DeploymentSystems.Bmc] = new[]
                {
                    "Makes the rules for a published package.",
                    "Packages go to " + bmc.InstallFolder + " on each PC, and those with a secret to "
                        + bmc.ClosedFolder + ". Checksums come from " + bmc.ChecksumPath + "."
                }
            };
        }

        private UIElement DrawSystem(string system, IEnumerable<string> lines)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = system, FontWeight = FontWeights.SemiBold });
            foreach (string line in lines) { DeliveryForm.AddText(text, "Hint", line); }
            var use = new CheckBox
            {
                Name = system + "Check", Content = text, IsChecked = systems.Uses(system),
                Margin = new Thickness(0, 0, 0, 16)
            };
            AutomationProperties.SetName(use, system);
            RoutedEventHandler change = delegate { UseSystem(system, use.IsChecked == true); };
            use.Checked += change;
            use.Unchecked += change;
            return use;
        }

        private void UseSystem(string system, bool isUsed)
        {
            DeploymentSystems.Show(settings, system, isUsed);
            Log.Write("Info", system + (isUsed ? " is shown" : " is hidden"));
            ShowSystems();
        }
    }
}
