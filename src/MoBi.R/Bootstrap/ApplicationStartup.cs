using System.Linq;
using MoBi.Core.Domain.UnitSystem;
using MoBi.Core.Extensions;
using MoBi.Core.Serialization.Xml.Services;
using MoBi.Core.Services;
using OSPSuite.CLI.Core;
using OSPSuite.Core.Domain.UnitSystem;
using OSPSuite.Infrastructure;
using OSPSuite.R;
using OSPSuite.Utility.Container;
using OSPSuite.Utility.Extensions;
using CoreRegister = MoBi.Core.CoreRegister;
using IContainer = OSPSuite.Utility.Container.IContainer;

namespace MoBi.R.Bootstrap
{
   internal class ApplicationStartup
   {
      public static void Initialize(ApiConfig apiConfig)
      {
         OSPSuite.R.Api.InitializeOnce(apiConfig, registerAction);
         OSPSuite.R.Api.Container.Resolve<IMoBiXmlSerializerRepository>().PerformMapping();
         CalculationMethodRepositoryInitialization.Initialize(OSPSuite.R.Api.Container);
         initializeMoBiDimensions(OSPSuite.R.Api.Container);
      }

      // OSPSuite.R registers and loads its own IDimensionFactory after the MoBi registrations, which leaves the
      // IMoBiDimensionFactory used by the MoBi context without any dimension: a simulation run through the context
      // fails with "Dimension 'Time' not available". Both factories share the same dimension instances.
      private static void initializeMoBiDimensions(IContainer container)
      {
         var dimensionFactory = container.Resolve<IDimensionFactory>();
         var moBiDimensionFactory = container.Resolve<IMoBiDimensionFactory>();
         if (ReferenceEquals(dimensionFactory, moBiDimensionFactory))
            return;

         dimensionFactory.Dimensions.ToList().Each(moBiDimensionFactory.AddDimension);
         moBiDimensionFactory.SetupDimensionMerging();
      }

      private static void registerAction(IContainer container)
      {
         container.AddRegister(x => x.FromType<CoreRegister>());
         container.AddRegister(x => x.FromType<InfrastructureRegister>());
         container.AddRegister(x => x.FromType<RRegister>());
         container.AddRegister(x => x.FromType<CLIRegister>());
      }
   }
}