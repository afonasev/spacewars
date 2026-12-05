using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
namespace Spacewars.Tests.PlayMode
{
    public sealed class LocalWreckNavigationTests
    {
        const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
        [Test] public void BundledNormalProfileLoadsWithValidatedLocalWreckQuotas()
        {
            var method=typeof(Spacewars.Presentation.PlayableBootstrap).GetMethod("LoadNormalProfile",BindingFlags.Static|BindingFlags.NonPublic);
            Assert.NotNull(method);var p=(PlayableProfile)method.Invoke(null,null);
            Assert.AreEqual(16,p.WreckReconcileSlotsPerTick);Assert.AreEqual(1024,p.WreckReconcileCellsPerTick);Assert.AreEqual(2,p.WreckReconcileQueriesPerTick);Assert.AreEqual(30,p.WreckResponseTicks);
            Assert.True(p.UsesRecastGroundRoutes);Assert.NotNull(p.AuthoredMap);
        }
    }
}
