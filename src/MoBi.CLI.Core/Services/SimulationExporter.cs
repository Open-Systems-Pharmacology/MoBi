using System.Threading.Tasks;
using MoBi.Core.Domain.Extensions;
using MoBi.Core.Domain.Model;
using OSPSuite.CLI.Core.Services;
using OSPSuite.Core.Domain;
using OSPSuite.Core.Domain.Services;
using OSPSuite.Core.Serialization.Exchange;
using OSPSuite.Core.Serialization.SimModel.Services;
using OSPSuite.Core.Services;
using OSPSuite.Utility.Extensions;

namespace MoBi.CLI.Core.Services
{
   public interface ISimulationExporter
   {
      Task ExportAsync(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions);
   }

   public class SimulationExporter : ISimulationExporter
   {
      private readonly ISimulationResultsCreator _simulationResultsCreator;
      private readonly ISimulationResultsToDataTableConverter _simulationResultsToDataTableConverter;
      private readonly ISimulationResultsExporter _simulationResultsExporter;
      private readonly ISimModelExporter _simModelExporter;
      private readonly ISimulationPersistor _simulationPersistor;
      private readonly IOSPSuiteLogger _logger;

      public SimulationExporter(
         ISimulationResultsCreator simulationResultsCreator,
         ISimulationResultsToDataTableConverter simulationResultsToDataTableConverter,
         ISimulationResultsExporter simulationResultsExporter,
         ISimModelExporter simModelExporter,
         ISimulationPersistor simulationPersistor,
         IOSPSuiteLogger logger)
      {
         _simulationResultsCreator = simulationResultsCreator;
         _simulationResultsToDataTableConverter = simulationResultsToDataTableConverter;
         _simulationResultsExporter = simulationResultsExporter;
         _simModelExporter = simModelExporter;
         _simulationPersistor = simulationPersistor;
         _logger = logger;
      }

      public async Task ExportAsync(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions)
      {
         var exportMode = simulationExportOptions.ExportMode;

         if (exportMode.HasFlag(SimulationExportMode.Csv))
            await exportResultsToCsvAsync(simulation, simulationExportOptions);

         if (exportMode.HasFlag(SimulationExportMode.Json))
            await exportResultsToJsonAsync(simulation, simulationExportOptions);

         if (exportMode.HasFlag(SimulationExportMode.Xml))
            exportSimModelXml(simulation, simulationExportOptions);

         if (exportMode.HasFlag(SimulationExportMode.Pkml))
            exportPkml(simulation, simulationExportOptions);

         if (exportMode.HasFlag(SimulationExportMode.Xlsx))
            _logger.AddWarning($"Export of simulation results to Excel is not supported and is skipped for simulation '{simulation.Name}'", simulationExportOptions.LogCategory);
      }

      private async Task exportResultsToCsvAsync(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions)
      {
         if (!canExportResultsOf(simulation, simulationExportOptions, "CSV"))
            return;

         //same layout and file name as the results exported by PK-Sim, so that the files can be read with the same tooling
         var fileName = simulationExportOptions.TargetCSVPathFor($"{simulation.Name}-Results");
         var simulationResults = _simulationResultsCreator.CreateResultsFrom(simulation.ResultsDataRepository);
         var dataTable = await _simulationResultsToDataTableConverter.ResultsToDataTableAsync(simulationResults, simulation);
         dataTable.ExportToCSV(fileName);
         _logger.AddDebug($"Exporting simulation results to '{fileName}'", simulationExportOptions.LogCategory);
      }

      private async Task exportResultsToJsonAsync(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions)
      {
         if (!canExportResultsOf(simulation, simulationExportOptions, "Json"))
            return;

         var fileName = simulationExportOptions.TargetPathFor(simulation, Constants.Filter.JSON_EXTENSION);
         await _simulationResultsExporter.ExportToJsonAsync(simulation, simulation.ResultsDataRepository, fileName);
         _logger.AddDebug($"Exporting simulation results to '{fileName}'", simulationExportOptions.LogCategory);
      }

      private bool canExportResultsOf(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions, string format)
      {
         if (simulation.HasResults)
            return true;

         _logger.AddWarning($"Simulation '{simulation.Name}' does not have any results and will not be exported to {format}", simulationExportOptions.LogCategory);
         return false;
      }

      private void exportSimModelXml(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions)
      {
         var fileName = simulationExportOptions.TargetPathFor(simulation, Constants.Filter.XML_EXTENSION);
         _simModelExporter.ExportSimModelXml(simulation, fileName);
         _logger.AddDebug($"Exporting simulation SimModel xml to '{fileName}'", simulationExportOptions.LogCategory);
      }

      private void exportPkml(IMoBiSimulation simulation, SimulationExportOptions simulationExportOptions)
      {
         var fileName = simulationExportOptions.TargetPathFor(simulation, Constants.Filter.PKML_EXTENSION);
         _simulationPersistor.Save(simulation.ToSimulationTransfer(), fileName);
         _logger.AddDebug($"Exporting simulation pkml to '{fileName}'", simulationExportOptions.LogCategory);
      }
   }
}
