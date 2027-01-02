using System;
using System.Threading.Tasks;
using System.Windows.Controls;
using Packaging.Delivery;
using Packaging.Files;
using Packaging.Packages;

namespace Packaging.Wizard
{
    /// <summary>The page with the values that every package uses when it has none of its own.</summary>
    internal sealed partial class PackageWindow
    {
        private const string DefaultsPage = "Defaults";

        private DeliveryForm defaultsForm;
        private DeliveryDefaults defaults;

        private void RegisterDefaults()
        {
            defaultsForm = new DeliveryForm(Find<TabControl>("DefaultsTabs"), false, DefaultsPage);
            Find<Button>("BrowseDefaultsChecksumButton").Click += delegate
            {
                Browse.ForFolder(Find<TextBox>("DefaultsChecksumFolderBox"));
            };
        }

        internal async Task ShowDefaults()
        {
            PackagesFolder folder = packages;
            BmcSettings settings = null;
            try
            {
                await Task.Run(() =>
                {
                    defaults = DeliveryDefaults.Read(folder);
                    settings = BmcSettings.Read(folder);
                });
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The values for all packages can't be shown", error);
                return;
            }
            defaultsForm.ShowForAll(systems.UsesIntune ? defaults : null);
            ShowBmcFolders(DefaultsPage, settings);
            ShowAction(DefaultsPage, "Organization defaults", "_Save");
        }

        /// <returns>Always null, because the first page says that it was saved.</returns>
        internal async Task<WizardResult> SaveDefaults()
        {
            // What is hidden was not changed, so it is neither checked nor saved.
            bool isFine = defaultsForm.Read(DeliveryAnswers.ForAll(defaults))
                && (!systems.UsesBmc || CheckBmcFolders(DefaultsPage));
            if (!isFine) { return null; }
            PackagesFolder folder = packages;
            try
            {
                await Task.Run(() => defaults.Save(folder));
            }
            catch (Exception error) when (IsExpected(error))
            {
                ShowError("The values were not saved", error);
                return null;
            }
            if (systems.UsesBmc && !await SaveBmcFolders(DefaultsPage)) { return null; }
            ShowHome();
            ShowPageMessage(ResultState.Success, "Organization defaults saved", "Packages without a value of their own "
                + "use them from now on. Make the files for " + systems.Names + " again where they should change.");
            return null;
        }
    }
}
