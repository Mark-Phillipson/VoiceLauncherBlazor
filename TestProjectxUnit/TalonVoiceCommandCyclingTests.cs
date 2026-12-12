using System.Linq;
using DataAccessLibrary.Models;
using RazorClassLibrary.Pages;
using RazorClassLibrary.Services;
using Xunit;

namespace TestProjectxUnit
{
    public class TalonVoiceCommandCyclingTests
    {
        [Theory]
        [InlineData("reliccoh", "Company of Heroes")]
        [InlineData("reliccoh3", "Company of Heroes 3")]
        [InlineData("reliccoh2", "Company of Heroes 2")]
        public void ApplicationMappingService_MapsCompanyOfHeroesProcessNames(string processName, string expectedDisplayName)
        {
            var service = new ApplicationMappingService();

            Assert.Equal(expectedDisplayName, service.GetDisplayName(processName));
        }

        [Fact]
        public void AutoMode_DisplaysTwentyFiveCommandsFromSeparateSectionsAndCyclesThroughPages()
        {
            var component = new TalonVoiceCommandSearch
            {
                AutoFilterByCurrentApp = true,
                Results = Enumerable.Range(1, 40)
                    .Select(i => new TalonVoiceCommand
                    {
                        Command = $"command {i}",
                        Script = string.Empty,
                        Application = i <= 20 ? "global" : "Company of Heroes",
                        FilePath = string.Empty
                    })
                    .ToList()
            };

            Assert.Equal(12, component.GetDisplayedGlobalCommands().Count);
            Assert.Equal(13, component.GetDisplayedApplicationCommands().Count);
            Assert.Equal("command 1", component.GetDisplayedCommands().First().Command);
            Assert.Equal(25, component.GetDisplayedCommands().Count);

            component.AdvanceCommandPage();
            Assert.Equal("command 13", component.GetDisplayedGlobalCommands().First().Command);
            Assert.Equal("command 33", component.GetDisplayedApplicationCommands().First().Command);
            Assert.Equal(25, component.GetDisplayedCommands().Count);

            component.AdvanceCommandPage();
            Assert.Equal(12, component.GetDisplayedGlobalCommands().Count);
            Assert.Equal(7, component.GetDisplayedApplicationCommands().Count);
            Assert.Equal(19, component.GetDisplayedCommands().Count);

            component.AdvanceCommandPage();
            Assert.Equal("command 1", component.GetDisplayedCommands().First().Command);
        }

        [Fact]
        public void ManualMode_DisplaysAllCommandsWithoutCycling()
        {
            var component = new TalonVoiceCommandSearch
            {
                AutoFilterByCurrentApp = false,
                Results = Enumerable.Range(1, 21)
                    .Select(i => new TalonVoiceCommand
                    {
                        Command = $"command {i}",
                        Script = string.Empty,
                        Application = "global",
                        FilePath = string.Empty
                    })
                    .ToList()
            };

            component.AdvanceCommandPage();

            Assert.Equal(21, component.GetDisplayedCommands().Count);
        }
    }
}
