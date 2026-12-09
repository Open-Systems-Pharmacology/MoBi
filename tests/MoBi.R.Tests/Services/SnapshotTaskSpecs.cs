using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OSPSuite.BDDHelper;
using OSPSuite.BDDHelper.Extensions;
using OSPSuite.CLI.Core.Services;
using OSPSuite.Utility;
using OSPSuite.Utility.Exceptions;
using static MoBi.R.Tests.HelperForSpecs;
using MoBiSimulation = MoBi.R.Domain.MoBiSimulation;
using ISnapshotTask = MoBi.R.Services.ISnapshotTask;

namespace MoBi.R.Tests.Services
{
   internal abstract class concern_for_SnapshotTask : ContextForIntegration<ISnapshotTask>
   {
      protected string _snapshotFile;

      public override void GlobalContext()
      {
         base.GlobalContext();
         sut = Api.GetSnapshotTask();
      }

      protected override void Context()
      {
         base.Context();
         _snapshotFile = DataTestFileFullPath("snapshot_no_pksim_modules.json");
      }
   }

   internal class When_loading_all_simulations_from_a_snapshot : concern_for_SnapshotTask
   {
      private MoBiSimulation[] _simulations;

      protected override void Because()
      {
         _simulations = sut.LoadSimulationsFromSnapshot(_snapshotFile);
      }

      [Observation]
      public void should_return_every_simulation_defined_in_the_snapshot()
      {
         _simulations.ShouldNotBeNull();
         _simulations.Length.ShouldBeGreaterThan(0);
      }
   }

   internal class When_loading_simulations_filtered_by_an_existing_simulation_name : concern_for_SnapshotTask
   {
      private MoBiSimulation[] _simulations;
      private string _existingSimulationName;

      protected override void Context()
      {
         base.Context();
         _existingSimulationName = sut.LoadSimulationsFromSnapshot(_snapshotFile).First().Name;
      }

      protected override void Because()
      {
         _simulations = sut.LoadSimulationsFromSnapshot(_snapshotFile, _existingSimulationName);
      }

      [Observation]
      public void should_return_only_simulations_whose_name_matches()
      {
         _simulations.Length.ShouldBeEqualTo(1);
         _simulations[0].Name.ShouldBeEqualTo(_existingSimulationName);
      }
   }

   internal class When_loading_simulations_filtered_by_a_name_that_does_not_exist : concern_for_SnapshotTask
   {
      private MoBiSimulation[] _simulations;

      protected override void Because()
      {
         _simulations = sut.LoadSimulationsFromSnapshot(_snapshotFile, "ThisSimulationDoesNotExist");
      }

      [Observation]
      public void should_return_an_empty_array()
      {
         _simulations.Length.ShouldBeEqualTo(0);
      }
   }

   internal class When_running_a_snapshot_export_using_the_convenient_method : concern_for_SnapshotTask
   {
      private readonly string _inputFolder = Path.Combine(Path.GetTempPath(), $"MoBi_SnapshotTask_Input_{Guid.NewGuid():N}");
      private readonly string _outputFolder = Path.Combine(Path.GetTempPath(), $"MoBi_SnapshotTask_Output_{Guid.NewGuid():N}");
      private readonly string _snapshotFileName = "snapshot_no_pksim_modules.json";

      protected override void Context()
      {
         base.Context();
         DirectoryHelper.CreateDirectory(_inputFolder);
         FileHelper.Copy(_snapshotFile, Path.Combine(_inputFolder, _snapshotFileName));
      }

      protected override void Because()
      {
         sut.RunSnapshot(_inputFolder, _outputFolder, exportMode: SnapshotExportMode.Project);
      }

      [Observation]
      public void should_write_the_mbp3_project_file_to_the_output_folder()
      {
         Directory.Exists(_outputFolder).ShouldBeTrue();
         File.Exists(Path.Combine(_outputFolder, "snapshot_no_pksim_modules.mbp3")).ShouldBeTrue();
      }

      public override void Cleanup()
      {
         base.Cleanup();
         DirectoryHelper.DeleteDirectory(_outputFolder, true);
         DirectoryHelper.DeleteDirectory(_inputFolder, true);
      }
   }

   internal abstract class concern_for_running_the_simulations_of_snapshots : concern_for_SnapshotTask
   {
      protected readonly string _inputFolder = Path.Combine(Path.GetTempPath(), $"MoBi_SnapshotTask_Input_{Guid.NewGuid():N}");
      protected readonly string _outputFolder = Path.Combine(Path.GetTempPath(), $"MoBi_SnapshotTask_Output_{Guid.NewGuid():N}");

      protected override void Context()
      {
         base.Context();
         DirectoryHelper.CreateDirectory(_inputFolder);
      }

      protected void CopyToInputFolder(string snapshotFileName) =>
         FileHelper.Copy(DataTestFileFullPath(snapshotFileName), Path.Combine(_inputFolder, snapshotFileName));

      protected string OutputFile(string fileName) => Path.Combine(_outputFolder, fileName);

      protected string SummaryFile => OutputFile($"{new DirectoryInfo(_outputFolder).Name}.csv");

      public override void Cleanup()
      {
         base.Cleanup();
         DirectoryHelper.DeleteDirectory(_outputFolder, true);
         DirectoryHelper.DeleteDirectory(_inputFolder, true);
      }
   }

   internal class When_running_the_simulations_of_a_snapshot : concern_for_running_the_simulations_of_snapshots
   {
      private const string RESULT_FILE_PREFIX = "snapshot_no_pksim_modules-test";

      protected override void Context()
      {
         base.Context();
         CopyToInputFolder("snapshot_no_pksim_modules.json");
      }

      protected override void Because()
      {
         sut.RunSimulations(_inputFolder, _outputFolder, SimulationExportMode.Csv | SimulationExportMode.Json | SimulationExportMode.Xml | SimulationExportMode.Pkml);
      }

      [Observation]
      public void should_export_the_simulation_results_to_csv_with_one_column_per_output()
      {
         var lines = File.ReadAllLines(OutputFile($"{RESULT_FILE_PREFIX}-Results.csv"));
         lines.Length.ShouldBeGreaterThan(1);

         var header = lines[0].Split(',');
         header.Length.ShouldBeEqualTo(3);
         header[0].ShouldBeEqualTo("\"IndividualId\"");
         header[1].ShouldBeEqualTo("\"Time [min]\"");
      }

      [Observation]
      public void should_export_the_simulation_results_to_json()
      {
         File.Exists(OutputFile($"{RESULT_FILE_PREFIX}.json")).ShouldBeTrue();
      }

      [Observation]
      public void should_export_the_simulation_to_sim_model_xml_and_pkml()
      {
         File.Exists(OutputFile($"{RESULT_FILE_PREFIX}.xml")).ShouldBeTrue();
         File.Exists(OutputFile($"{RESULT_FILE_PREFIX}.pkml")).ShouldBeTrue();
      }

      [Observation]
      public void should_list_the_simulation_in_the_summary_file()
      {
         File.ReadAllLines(SummaryFile).ShouldOnlyContainInOrder("\"Sim_id\"", "test");
      }
   }

   internal class When_running_the_simulations_of_a_folder_containing_a_snapshot_that_is_not_a_mobi_snapshot : concern_for_running_the_simulations_of_snapshots
   {
      protected override void Context()
      {
         base.Context();
         CopyToInputFolder("snapshot_no_pksim_modules.json");
         CopyToInputFolder("test.json");
      }

      [Observation]
      public void should_fail_after_having_exported_the_simulations_of_the_mobi_snapshot()
      {
         The.Action(() => sut.RunSimulations(_inputFolder, _outputFolder)).ShouldThrowAn<OSPSuiteException>();
         File.Exists(OutputFile("snapshot_no_pksim_modules-test-Results.csv")).ShouldBeTrue();
      }
   }

   internal class When_running_the_simulations_of_a_snapshot_containing_a_simulation_that_cannot_be_loaded : concern_for_running_the_simulations_of_snapshots
   {
      private Exception _exception;

      protected override void Context()
      {
         base.Context();
         var snapshot = JObject.Parse(File.ReadAllText(_snapshotFile));
         var simulations = (JArray)snapshot["Simulations"];
         var invalidSimulation = simulations[0].DeepClone();
         invalidSimulation["Name"] = "invalid";
         invalidSimulation["Configuration"]["ModuleConfigurations"][0]["Module"] = "ThisModuleDoesNotExist";
         simulations.Add(invalidSimulation);
         File.WriteAllText(Path.Combine(_inputFolder, "snapshot.json"), snapshot.ToString());
      }

      protected override void Because()
      {
         try
         {
            sut.RunSimulations(_inputFolder, _outputFolder);
         }
         catch (Exception e)
         {
            _exception = e;
         }
      }

      [Observation]
      public void should_fail()
      {
         _exception.ShouldBeAnInstanceOf<OSPSuiteException>();
         _exception.Message.Contains("1 simulation failed to load, run or export").ShouldBeTrue();
      }

      [Observation]
      public void should_only_export_the_simulation_that_could_be_loaded()
      {
         File.Exists(OutputFile("snapshot-test-Results.csv")).ShouldBeTrue();
         File.Exists(OutputFile("snapshot-invalid-Results.csv")).ShouldBeFalse();
      }
   }
}