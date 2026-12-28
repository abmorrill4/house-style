using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class TestIsolationTests
    {
        private static string Repo
        {
            get
            {
                var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
                return d.FullName;
            }
        }

        // "file|the whole line, trimmed", then why it is allowed. A changed or new line fails until it is listed here.
        private static void AssertOnlyListed(Regex asks, string[] folders, Dictionary<string, string> allowed)
        {
            var found = folders.SelectMany(folder => Directory.GetFiles(Path.Combine(Repo, folder), "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\") && Path.GetFileName(f) != "TestIsolationTests.cs")
                .SelectMany(f => File.ReadAllLines(f)
                    .Where(line => !line.TrimStart().StartsWith("//") && asks.IsMatch(line))
                    .Select(line => Path.GetFileName(f) + "|" + line.Trim()))
                .Distinct().ToList();
            Assert.Empty(found.Except(allowed.Keys));
            Assert.Empty(allowed.Keys.Except(found));
        }

        // A shipped build takes its key, settings and folders from Settings and Windows, not from the environment.
        [Fact]
        public void ProductCodeReadsOnlyTheListedEnvironmentVariables()
        {
            AssertOnlyListed(new Regex(@"GetEnvironmentVariables?\b|ExpandEnvironmentVariables"), new[] { "src" }, new Dictionary<string, string>
            {
                { @"GitProcess.cs|foreach (var dir in (Environment.GetEnvironmentVariable(""PATH"") ?? """").Split(';'))", "finds git" },
                { @"ReportBuilder.cs|var env = Environment.GetEnvironmentVariable(PluginSettings.EnvKeyName);", "takes a key out of a report" },
                { @"ReportBuilder.cs|var gateway = Environment.GetEnvironmentVariable(PluginSettings.GatewayEnvKeyName);", "takes a key out of a report" },
                { @"PluginSettings.cs|var env = FlareAI.Core.Update.UpdateCheck.EnvironmentOverride(Environment.GetEnvironmentVariable(FeedbackUrlEnvVar));", "a test server on this computer only" },
                { @"UpdateCheck.cs|Url = url ?? EnvironmentOverride(Environment.GetEnvironmentVariable(UrlEnvVar)) ?? DefaultUrl;", "a test server on this computer only" },
                { @"E2EHook.cs|var dir = Environment.GetEnvironmentVariable(EnvVar);", "the live tests' run folder" },
                { @"E2EHook.cs|return string.IsNullOrEmpty(Environment.GetEnvironmentVariable(EnvVar)) ? null : p;", "the live tests' run folder" },
            });
        }

        // Tests move what Paths.Folder returns under a temp folder. Code that asks Windows itself escapes that.
        [Fact]
        public void OnlyTheListedLinesAskForTheWritersFoldersThemselves()
        {
            var folder = "(ApplicationData|LocalApplicationData|MyDocuments|Personal|UserProfile|Desktop|DesktopDirectory)";
            var asks = new Regex(@"(?<!\bFolder\(Environment\.)SpecialFolder\." + folder + @"\b|GetFolderPath\(\\?['""]" + folder +
                                 @"|(GetEnvironmentVariable|ExpandEnvironmentVariables)\(@?""%?(APPDATA|LOCALAPPDATA|USERPROFILE|HOMEPATH)");
            AssertOnlyListed(asks, new[] { "src", "tests" }, new Dictionary<string, string>
            {
                { @"ReportBuilder.cs|Place(places, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ""%LOCALAPPDATA%"");", "reads, to take paths out of a report" },
                { @"ReportBuilder.cs|Place(places, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ""%APPDATA%"");", "reads, to take paths out of a report" },
                { @"ReportBuilder.cs|Place(places, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), ""%DOCUMENTS%"");", "reads, to take paths out of a report" },
                { @"ReportBuilder.cs|Place(places, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ""%USERPROFILE%"");", "reads, to take paths out of a report" },
                { @"FindingsPanel.cs|InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),", "where a file dialog opens" },
                { @"SendDiagnosticsForm.cs|var folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);", "writes only when the writer presses the button; no test opens this form" },
                { @"FeedbackTests.cs|var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);", "a path in a report, never written" },
                { @"FeedbackTests.cs|var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);", "a path in a report, never written" },
                { @"FeedbackTests.cs|var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);", "a path in a report, never written" },
                { @"FeedbackTests.cs|var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);", "a path in a report, never written" },
            });
        }

        [Fact]
        public void TestsCreateAppDomainsOnlyWithTheRunsFolders()
        {
            AssertOnlyListed(new Regex(@"AppDomain\.CreateDomain"), new[] { "tests" }, new Dictionary<string, string>
            {
                { @"IsolatedTestFramework.cs|var domain = AppDomain.CreateDomain(name, null, setup);", "the helper itself" },
            });
        }
    }
}
