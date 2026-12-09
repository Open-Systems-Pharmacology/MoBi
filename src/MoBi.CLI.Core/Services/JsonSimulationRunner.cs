using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MoBi.CLI.Core.RunOptions;
using MoBi.Core.Domain.Model;
using MoBi.Core.Snapshots.Services;
using OSPSuite.Assets.Extensions;
using OSPSuite.CLI.Core.Services;
using OSPSuite.Core.Domain;
using OSPSuite.Core.Extensions;
using OSPSuite.Core.Services;
using OSPSuite.Utility;
using OSPSuite.Utility.Exceptions;
using OSPSuite.Utility.Extensions;
using SnapshotProject = MoBi.Core.Snapshots.Project;

namespace MoBi.CLI.Core.Services
{
   public class JsonSimulationRunner : IBatchRunner<MoBiJsonRunOptions>
   {
      private readonly ISnapshotTask _snapshotTask;
      private readonly ISimulationExporter _simulationExporter;
      private readonly IProjectTask _projectTask;
      private readonly IOSPSuiteLogger _logger;

      public JsonSimulationRunner(
         ISnapshotTask snapshotTask,
         ISimulationExporter simulationExporter,
         IProjectTask projectTask,
         IOSPSuiteLogger logger)
      {
         _snapshotTask = snapshotTask;
         _simulationExporter = simulationExporter;
         _projectTask = projectTask;
         _logger = logger;
      }

      public async Task RunBatchAsync(MoBiJsonRunOptions runOptions)
      {
         _logger.AddInfo($"Starting batch run: {DateTime.Now.ToIsoFormat()}");

         await Task.Run(() => startJsonSimulationRun(runOptions));

         _logger.AddInfo($"Batch run finished: {DateTime.Now.ToIsoFormat()}");
      }

      private async Task startJsonSimulationRun(MoBiJsonRunOptions runOptions)
      {
         var inputFolder = runOptions.InputFolder;
         var outputFolder = runOptions.OutputFolder;
         var exportMode = runOptions.ExportMode;

         var inputDirectory = new DirectoryInfo(inputFolder);
         if (!inputDirectory.Exists)
            throw new OSPSuiteException($"Input folder '{inputFolder}' does not exist");

         var allSnapshotFiles = inputDirectory.GetFiles(Constants.Filter.JSON_FILTER);
         if (allSnapshotFiles.Length == 0)
            throw new OSPSuiteException($"No snapshot file found in '{inputFolder}'");

         var outputDirectory = new DirectoryInfo(outputFolder);
         if (!outputDirectory.Exists)
         {
            _logger.AddDebug($"Creating folder '{outputFolder}'");
            outputDirectory.Create();
         }

         var begin = DateTime.UtcNow;
         _logger.AddInfo($"Found {allSnapshotFiles.Length} files in '{inputFolder}'");

         var batchRun = new BatchRun();
         foreach (var snapshotFile in allSnapshotFiles)
         {
            await runAndExportSimulationsInSnapshotFile(snapshotFile, outputFolder, exportMode, batchRun);
         }

         var timeSpent = DateTime.UtcNow - begin;
         var exportedCount = batchRun.ExportedSimulationNames.Count;
         _logger.AddInfo($"{exportedCount} {"simulation".PluralizeIf(exportedCount)} calculated and exported in {timeSpent.ToDisplay()}");

         createSummaryFileIn(outputDirectory, exportMode, batchRun.ExportedSimulationNames);

         if (batchRun.HasFailures)
            throw new OSPSuiteException(batchRun.FailureMessage);
      }

      private async Task runAndExportSimulationsInSnapshotFile(FileInfo snapshotFile, string outputFolder, SimulationExportMode exportMode, BatchRun batchRun)
      {
         _logger.AddInfo($"Starting batch simulation export for file '{snapshotFile}'");
         try
         {
            //the exported files are prefixed with the name of the snapshot file, which is unique in the input folder,
            //and not with the project name stored in the snapshot, which two snapshot files can share
            var snapshotName = FileHelper.FileNameFromFileFullPath(snapshotFile.FullName);

            var snapshot = await _snapshotTask.LoadSnapshotFromFileAsync<SnapshotProject>(snapshotFile.FullName);
            var project = await _snapshotTask.LoadProjectFromSnapshotAsync(snapshot, runSimulations: true);
            if (project == null)
               throw new OSPSuiteException($"Failed to load snapshot '{snapshotFile.FullName}'.");

            var numberOfSimulations = project.Simulations.Count;
            _logger.AddInfo($"{numberOfSimulations} {"simulation".PluralizeIf(numberOfSimulations)} found in file '{snapshotFile}'", snapshotName);

            //a simulation that cannot be loaded is only logged by the snapshot loader and is missing from the project
            var simulationNamesInSnapshot = snapshot.Simulations?.Select(x => x.Name) ?? Enumerable.Empty<string>();
            var loadedSimulationNames = project.Simulations.AllNames().ToList();
            foreach (var simulationName in simulationNamesInSnapshot)
            {
               //only one occurrence is removed so that simulations sharing a name are counted one by one
               if (loadedSimulationNames.Remove(simulationName))
                  continue;

               batchRun.FailedSimulationCount++;
               _logger.AddError($"Simulation '{simulationName}' could not be loaded", snapshotName);
            }

            var simulationExportOptions = new SimulationExportOptions
            {
               OutputFolder = outputFolder,
               ExportMode = exportMode,
               ProjectName = snapshotName,
               PrependProjectName = true
            };

            foreach (var simulation in project.Simulations)
            {
               await exportSimulation(simulation, simulationExportOptions, batchRun);
            }
         }
         catch (Exception e)
         {
            batchRun.FailedSnapshotCount++;
            _logger.AddException(e);
         }
         finally
         {
            //Ensure that we reset the project to avoid any leaks
            _projectTask.CloseProject();
         }
      }

      private async Task exportSimulation(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions, BatchRun batchRun)
      {
         try
         {
            _logger.AddDebug($"Starting batch simulation export for simulation '{simulation.Name}'", simulationExportOptions.LogCategory);
            await _simulationExporter.ExportAsync(simulation, simulationExportOptions);

            //a simulation that could not be run when the snapshot was loaded has no results
            if (!simulation.HasResults)
            {
               batchRun.FailedSimulationCount++;
               _logger.AddError($"Simulation '{simulation.Name}' could not be run", simulationExportOptions.LogCategory);
               return;
            }

            batchRun.ExportedSimulationNames.Add(simulation.Name);
         }
         catch (Exception e)
         {
            batchRun.FailedSimulationCount++;
            _logger.AddException(e);
         }
      }

      private void createSummaryFileIn(DirectoryInfo outputDirectory, SimulationExportMode exportMode, IReadOnlyList<string> simulationNames)
      {
         if (!exportMode.HasFlag(SimulationExportMode.Csv))
            return;

         var dataTable = new DataTable(outputDirectory.Name);
         dataTable.Columns.Add("Sim_id", typeof(string));
         foreach (var simulationName in simulationNames)
         {
            var row = dataTable.NewRow();
            row[0] = simulationName;
            dataTable.Rows.Add(row);
         }

         var fileName = Path.Combine(outputDirectory.FullName, $"{outputDirectory.Name}.csv");
         _logger.AddDebug($"Exporting simulation file names to '{fileName}'");
         dataTable.ExportToCSV(fileName);
      }

      private class BatchRun
      {
         public List<string> ExportedSimulationNames { get; } = new List<string>();
         public int FailedSnapshotCount { get; set; }
         public int FailedSimulationCount { get; set; }

         public bool HasFailures => FailedSnapshotCount > 0 || FailedSimulationCount > 0;

         public string FailureMessage
         {
            get
            {
               var failures = new List<string>();
               if (FailedSnapshotCount > 0)
                  failures.Add($"{FailedSnapshotCount} {"snapshot".PluralizeIf(FailedSnapshotCount)} failed to load");

               if (FailedSimulationCount > 0)
                  failures.Add($"{FailedSimulationCount} {"simulation".PluralizeIf(FailedSimulationCount)} failed to load, run or export");

               return $"{failures.ToString(" and ")}. See the log for details.";
            }
         }
      }
   }
}
