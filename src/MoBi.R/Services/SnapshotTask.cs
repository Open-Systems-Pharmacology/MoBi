using System;
using System.Linq;
using MoBi.CLI.Core.RunOptions;
using OSPSuite.CLI.Core.RunOptions;
using OSPSuite.CLI.Core.Services;
using MoBiSimulation = MoBi.R.Domain.MoBiSimulation;
using CoreSnapshotTask = MoBi.Core.Snapshots.Services.ISnapshotTask;

namespace MoBi.R.Services
{
   public interface ISnapshotTask
   {
      /// <summary>
      ///    Loads the simulations stored in the snapshot file at <paramref name="snapshotFile" />. If
      ///    <paramref name="simulationNames" /> is provided, only the simulations whose names match are returned.
      ///    Matching is ordinal and case-sensitive, consistent with the rest of the OSP suite's name lookups.
      ///    When no name is supplied, every simulation contained in the snapshot is returned (equivalent to opening the
      ///    snapshot in MoBi).
      /// </summary>
      MoBiSimulation[] LoadSimulationsFromSnapshot(string snapshotFile, params string[] simulationNames);

      /// <summary>
      ///    Runs the snapshot workflow for the given <paramref name="inputFolder" /> and <paramref name="outputFolder" />
      ///    using sensible defaults for the remaining options. Optional <paramref name="folders" /> can be provided to
      ///    process each folder pair instead of the single input/output pair.
      /// </summary>
      void RunSnapshot(string inputFolder, string outputFolder, bool runSimulations = true,
         SnapshotExportMode exportMode = SnapshotExportMode.Snapshot, params string[] folders);

      /// <summary>
      ///    Runs every simulation of every snapshot file found in <paramref name="inputFolder" /> and exports them to
      ///    <paramref name="outputFolder" /> in the formats selected by <paramref name="exportMode" />.
      ///    Throws once all snapshots were processed if a snapshot could not be loaded or a simulation could not be run.
      /// </summary>
      void RunSimulations(string inputFolder, string outputFolder, SimulationExportMode exportMode = SimulationExportMode.Csv);
   }

   public class SnapshotTask : ISnapshotTask
   {
      private readonly CoreSnapshotTask _snapshotTask;
      private readonly IBatchRunner<MoBiSnapshotRunOptions> _snapshotRunner;
      private readonly IBatchRunner<MoBiJsonRunOptions> _simulationRunner;

      public SnapshotTask(CoreSnapshotTask snapshotTask, IBatchRunner<MoBiSnapshotRunOptions> snapshotRunner, IBatchRunner<MoBiJsonRunOptions> simulationRunner)
      {
         _snapshotTask = snapshotTask;
         _snapshotRunner = snapshotRunner;
         _simulationRunner = simulationRunner;
      }

      public MoBiSimulation[] LoadSimulationsFromSnapshot(string snapshotFile, params string[] simulationNames)
      {
         var project = _snapshotTask.LoadProjectFromSnapshotFileAsync(snapshotFile, runSimulations: false).GetAwaiter().GetResult();
         if (project == null)
            return Array.Empty<MoBiSimulation>();

         var allSimulations = project.Simulations;

         var matched = simulationNames.Length == 0
            ? allSimulations
            : allSimulations.Where(x => simulationNames.Contains(x.Name));

         return matched.Select(x => new MoBiSimulation(x)).ToArray();
      }

      public void RunSnapshot(string inputFolder, string outputFolder, bool runSimulations = true,
         SnapshotExportMode exportMode = SnapshotExportMode.Snapshot, params string[] folders)
      {
         var runOptions = new MoBiSnapshotRunOptions
         {
            InputFolder = inputFolder,
            OutputFolder = outputFolder,
            RunSimulations = runSimulations,
            ExportMode = exportMode,
            Folders = folders
         };

         _snapshotRunner.RunBatchAsync(runOptions).GetAwaiter().GetResult();
      }

      public void RunSimulations(string inputFolder, string outputFolder, SimulationExportMode exportMode = SimulationExportMode.Csv)
      {
         var runOptions = new MoBiJsonRunOptions
         {
            InputFolder = inputFolder,
            OutputFolder = outputFolder,
            ExportMode = exportMode
         };

         _simulationRunner.RunBatchAsync(runOptions).GetAwaiter().GetResult();
      }
   }
}
