using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FakeItEasy;
using MoBi.CLI.Core.RunOptions;
using MoBi.CLI.Core.Services;
using MoBi.Core.Domain.Model;
using MoBi.Core.Snapshots.Services;
using OSPSuite.BDDHelper;
using OSPSuite.BDDHelper.Extensions;
using OSPSuite.CLI.Core.Services;
using OSPSuite.Core.Services;
using OSPSuite.Utility;
using OSPSuite.Utility.Exceptions;
using SnapshotProject = MoBi.Core.Snapshots.Project;
using SnapshotSimulation = MoBi.Core.Snapshots.Simulation;

namespace MoBi.CLI
{
   public abstract class concern_for_JsonSimulationRunner : ContextSpecificationAsync<JsonSimulationRunner>
   {
      protected ISnapshotTask _snapshotTask;
      protected ISimulationExporter _simulationExporter;
      protected IProjectTask _projectTask;
      protected IOSPSuiteLogger _logger;
      protected MoBiJsonRunOptions _runOptions;
      protected string _inputFolder;
      protected string _outputFolder;
      protected Exception _exception;

      protected string SummaryFile => Path.Combine(_outputFolder, $"{new DirectoryInfo(_outputFolder).Name}.csv");

      protected override Task Context()
      {
         _snapshotTask = A.Fake<ISnapshotTask>();
         _simulationExporter = A.Fake<ISimulationExporter>();
         _projectTask = A.Fake<IProjectTask>();
         _logger = A.Fake<IOSPSuiteLogger>();
         sut = new JsonSimulationRunner(_snapshotTask, _simulationExporter, _projectTask, _logger);

         var rootFolder = Path.Combine(Path.GetTempPath(), $"MoBi_JsonSimulationRunner_{Guid.NewGuid():N}");
         _inputFolder = Path.Combine(rootFolder, "Input");
         _outputFolder = Path.Combine(rootFolder, "Output");
         Directory.CreateDirectory(_inputFolder);

         _runOptions = new MoBiJsonRunOptions
         {
            InputFolder = _inputFolder,
            OutputFolder = _outputFolder,
            ExportMode = SimulationExportMode.Csv | SimulationExportMode.Pkml
         };

         return _completed;
      }

      protected override async Task Because()
      {
         try
         {
            await sut.RunBatchAsync(_runOptions);
         }
         catch (Exception e)
         {
            _exception = e;
         }
      }

      protected string CreateSnapshotFile(string name)
      {
         var snapshotFile = Path.Combine(_inputFolder, $"{name}.json");
         File.WriteAllText(snapshotFile, "{}");
         return snapshotFile;
      }

      /// <summary>
      ///    Creates the snapshot file <paramref name="name" /> defining the <paramref name="loadedSimulations" /> and the
      ///    <paramref name="simulationNamesNotLoaded" />. Only the former are part of the project loaded from it.
      /// </summary>
      protected void CreateSnapshot(string name, IMoBiSimulation[] loadedSimulations, params string[] simulationNamesNotLoaded)
      {
         var snapshotFile = CreateSnapshotFile(name);
         var snapshot = new SnapshotProject
         {
            Name = "Project",
            Simulations = loadedSimulations.Select(x => x.Name).Concat(simulationNamesNotLoaded).Select(x => new SnapshotSimulation { Name = x }).ToArray()
         };

         var project = new MoBiProject { Name = snapshot.Name };
         foreach (var simulation in loadedSimulations)
         {
            project.AddSimulation(simulation);
         }

         A.CallTo(() => _snapshotTask.LoadSnapshotFromFileAsync<SnapshotProject>(snapshotFile)).Returns(snapshot);
         A.CallTo(() => _snapshotTask.LoadProjectFromSnapshotAsync(snapshot, true)).Returns(project);
      }

      protected IMoBiSimulation SimulationNamed(string name, bool hasResults)
      {
         var simulation = A.Fake<IMoBiSimulation>();
         A.CallTo(() => simulation.Name).Returns(name);
         A.CallTo(() => simulation.HasResults).Returns(hasResults);
         return simulation;
      }

      public override async Task Cleanup()
      {
         await base.Cleanup();
         DirectoryHelper.DeleteDirectory(Directory.GetParent(_inputFolder).FullName, true);
      }
   }

   public class When_running_the_simulations_of_a_snapshot_file : concern_for_JsonSimulationRunner
   {
      private IMoBiSimulation _simulation;
      private SimulationExportOptions _exportOptions;

      protected override async Task Context()
      {
         await base.Context();
         _simulation = SimulationNamed("Sim", hasResults: true);
         CreateSnapshot("snapshot", new[] { _simulation });
         A.CallTo(() => _simulationExporter.ExportAsync(_simulation, A<SimulationExportOptions>._))
            .Invokes(x => _exportOptions = x.GetArgument<SimulationExportOptions>(1));
      }

      [Observation]
      public void should_not_fail()
      {
         _exception.ShouldBeNull();
      }

      [Observation]
      public void should_export_the_simulation_to_the_output_folder_using_the_name_of_the_snapshot_file_as_prefix()
      {
         _exportOptions.OutputFolder.ShouldBeEqualTo(_outputFolder);
         _exportOptions.ExportMode.ShouldBeEqualTo(SimulationExportMode.Csv | SimulationExportMode.Pkml);
         _exportOptions.ProjectName.ShouldBeEqualTo("snapshot");
         _exportOptions.PrependProjectName.ShouldBeTrue();
      }

      [Observation]
      public void should_list_the_simulation_in_the_summary_file()
      {
         File.ReadAllText(SummaryFile).Contains("Sim").ShouldBeTrue();
      }

      [Observation]
      public void should_close_the_project()
      {
         A.CallTo(() => _projectTask.CloseProject()).MustHaveHappenedOnceExactly();
      }
   }

   public class When_running_the_simulations_of_a_snapshot_file_without_csv_export : concern_for_JsonSimulationRunner
   {
      protected override async Task Context()
      {
         await base.Context();
         _runOptions.ExportMode = SimulationExportMode.Pkml;
         CreateSnapshot("snapshot", new[] { SimulationNamed("Sim", hasResults: true) });
      }

      [Observation]
      public void should_not_create_the_summary_file()
      {
         File.Exists(SummaryFile).ShouldBeFalse();
      }
   }

   public class When_running_a_snapshot_file_containing_a_simulation_that_could_not_be_run : concern_for_JsonSimulationRunner
   {
      protected override async Task Context()
      {
         await base.Context();
         CreateSnapshot("snapshot", new[] { SimulationNamed("RunSim", hasResults: true), SimulationNamed("FailedSim", hasResults: false) });
      }

      [Observation]
      public void should_fail_once_all_simulations_were_processed()
      {
         _exception.ShouldBeAnInstanceOf<OSPSuiteException>();
         _exception.Message.Contains("1 simulation failed to load, run or export").ShouldBeTrue();
      }

      [Observation]
      public void should_only_list_the_simulation_that_was_run_in_the_summary_file()
      {
         var summary = File.ReadAllText(SummaryFile);
         summary.Contains("RunSim").ShouldBeTrue();
         summary.Contains("FailedSim").ShouldBeFalse();
      }
   }

   public class When_running_a_snapshot_file_containing_a_simulation_that_could_not_be_loaded : concern_for_JsonSimulationRunner
   {
      private IMoBiSimulation _loadedSimulation;

      protected override async Task Context()
      {
         await base.Context();
         _loadedSimulation = SimulationNamed("LoadedSim", hasResults: true);
         CreateSnapshot("snapshot", new[] { _loadedSimulation }, "NotLoadedSim");
      }

      [Observation]
      public void should_fail_once_all_simulations_were_processed()
      {
         _exception.ShouldBeAnInstanceOf<OSPSuiteException>();
         _exception.Message.Contains("1 simulation failed to load, run or export").ShouldBeTrue();
      }

      [Observation]
      public void should_still_export_the_simulation_that_was_loaded()
      {
         A.CallTo(() => _simulationExporter.ExportAsync(_loadedSimulation, A<SimulationExportOptions>._)).MustHaveHappened();
      }

      [Observation]
      public void should_log_the_name_of_the_simulation_that_could_not_be_loaded()
      {
         A.CallTo(_logger).Where(x => x.Method.Name == nameof(IOSPSuiteLogger.AddToLog) && x.Arguments.Get<string>(0).Contains("NotLoadedSim")).MustHaveHappened();
      }
   }

   public class When_running_a_snapshot_file_containing_two_simulations_with_the_same_name_of_which_only_one_could_be_loaded : concern_for_JsonSimulationRunner
   {
      protected override async Task Context()
      {
         await base.Context();
         CreateSnapshot("snapshot", new[] { SimulationNamed("Sim", hasResults: true) }, "Sim");
      }

      [Observation]
      public void should_fail_because_of_the_simulation_that_could_not_be_loaded()
      {
         _exception.ShouldBeAnInstanceOf<OSPSuiteException>();
         _exception.Message.Contains("1 simulation failed to load, run or export").ShouldBeTrue();
      }
   }

   public class When_running_a_folder_containing_a_snapshot_file_that_cannot_be_loaded : concern_for_JsonSimulationRunner
   {
      private IMoBiSimulation _simulation;

      protected override async Task Context()
      {
         await base.Context();
         var invalidSnapshotFile = CreateSnapshotFile("invalid");
         A.CallTo(() => _snapshotTask.LoadSnapshotFromFileAsync<SnapshotProject>(invalidSnapshotFile)).Throws(new OSPSuiteException("Cannot load"));

         _simulation = SimulationNamed("Sim", hasResults: true);
         CreateSnapshot("valid", new[] { _simulation });
      }

      [Observation]
      public void should_fail_once_all_snapshot_files_were_processed()
      {
         _exception.ShouldBeAnInstanceOf<OSPSuiteException>();
         _exception.Message.Contains("1 snapshot failed to load").ShouldBeTrue();
      }

      [Observation]
      public void should_still_export_the_simulations_of_the_other_snapshot_files()
      {
         A.CallTo(() => _simulationExporter.ExportAsync(_simulation, A<SimulationExportOptions>._)).MustHaveHappened();
      }

      [Observation]
      public void should_close_the_project_for_each_snapshot_file()
      {
         A.CallTo(() => _projectTask.CloseProject()).MustHaveHappenedTwiceExactly();
      }
   }

   public class When_running_the_simulations_of_a_folder_without_snapshot_file : concern_for_JsonSimulationRunner
   {
      [Observation]
      public void should_fail()
      {
         _exception.ShouldBeAnInstanceOf<OSPSuiteException>();
      }
   }

   public class When_running_the_simulations_of_a_folder_that_does_not_exist : concern_for_JsonSimulationRunner
   {
      protected override async Task Context()
      {
         await base.Context();
         _runOptions.InputFolder = Path.Combine(_inputFolder, "DoesNotExist");
      }

      [Observation]
      public void should_fail()
      {
         _exception.ShouldBeAnInstanceOf<OSPSuiteException>();
      }
   }
}
