using System;
using System.IO;
using System.Reflection;
using System.Linq;
using NUnit.Framework;
using Spacewars.Simulation;
using Spacewars.Presentation;
using UnityEngine;

namespace Spacewars.Tests.PlayMode
{
    public sealed class ProtectiveMatrixLabTests
    {
        [Test]
        public void FieldsAppearUnderMatrixCanBeEditedAndReloaded()
        {
            var folder=Path.Combine(Path.GetTempPath(),"spacewars-matrix-lab-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var path=Path.Combine(folder,"balance.json");
                var store=NativeBalanceStore.ForApplication(PlayableProfile.Default,path);
                var data=store.Selected.CopyData();
                TestContext.WriteLine($"{store.SelectedId}@{store.SelectedVersion}");
                var labels=typeof(NativeBalanceStore).Assembly.GetType("Spacewars.Presentation.NativeBalanceLabels");
                var entity=labels.GetMethod("Entity",BindingFlags.Static|BindingFlags.NonPublic);
                foreach(var field in OrbitalProfileMetadata.MatrixFields)
                {
                    Assert.True(NativeBalanceFields.LabEditable(field));
                    Assert.AreEqual("Защитная матрица",entity.Invoke(null,new object[]{field}));
                    NativeBalanceFields.Write(field,data,field.Read(data)+field.Step);
                }
                store.Save("Настройка матрицы",data);
                var reopened=new NativeBalanceStore(PlayableProfile.Default,path);
                reopened.Select(store.SelectedId,store.SelectedVersion);
                var saved=reopened.Selected.CopyData();
                foreach(var field in OrbitalProfileMetadata.MatrixFields)Assert.AreEqual(field.Read(data),field.Read(saved),1e-8,field.Label);
                Assert.IsNotNull(Resources.Load<Texture2D>("OrbitalIcons/protective-matrix"));
                Assert.IsNotNull(Resources.Load<AudioClip>("Sfx/Voice/system-matrix-activated"));
            }
            finally {Directory.Delete(folder,true);}
        }
    }
}
