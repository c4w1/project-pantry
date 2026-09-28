using System.ComponentModel;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

public class MainViewModelTests
{
    [Fact]
    public void Title_IsSetOnConstruction()
    {
        var vm = new MainViewModel();

        Assert.Equal("Project Pantry", vm.Title);
    }

    [Fact]
    public void SettingName_RaisesPropertyChanged()
    {
        var vm = new MainViewModel();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Name = "Cameron";

        Assert.Contains(nameof(MainViewModel.Name), raised);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void GreetCommand_CannotExecute_WhenNameIsBlank(string name)
    {
        var vm = new MainViewModel { Name = name };

        Assert.False(vm.GreetCommand.CanExecute(null));
    }

    [Fact]
    public void GreetCommand_CanExecuteChanged_FiresWhenNameChanges()
    {
        var vm = new MainViewModel();
        var fired = false;
        vm.GreetCommand.CanExecuteChanged += (_, _) => fired = true;

        vm.Name = "Cameron";

        Assert.True(fired);
        Assert.True(vm.GreetCommand.CanExecute(null));
    }

    [Fact]
    public void GreetCommand_SetsGreeting()
    {
        var vm = new MainViewModel { Name = "  Cameron " };

        vm.GreetCommand.Execute(null);

        Assert.Equal("Welcome to your pantry, Cameron!", vm.Greeting);
    }

    [Fact]
    public void SettingIsBusy_AlsoNotifiesIsNotBusy()
    {
        var vm = new MainViewModel();
        var raised = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.IsBusy = true;

        Assert.Contains(nameof(ViewModelBase.IsBusy), raised);
        Assert.Contains(nameof(ViewModelBase.IsNotBusy), raised);
        Assert.False(vm.IsNotBusy);
    }
}
