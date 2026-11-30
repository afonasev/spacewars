using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class NativeAiCurrentSafe7109FundingWindowDiagnosticTests
    {
        private const BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        private static object Get(object x,string name){var f=x.GetType().GetField(name,F);Assert.NotNull(f,name);return f.GetValue(x);}

        private sealed class ReadOnlyByteCollectionJsonConverter:JsonConverter
        {
            private static readonly ReadOnlyCollection<string> DecimalTokens=Array.AsReadOnly(Enumerable.Range(0,256).Select(x=>x.ToString(CultureInfo.InvariantCulture)).ToArray());
            public override bool CanConvert(Type objectType)=>objectType==typeof(ReadOnlyCollection<byte>);
            public override bool CanRead=>false;
            public override void WriteJson(JsonWriter writer,object value,JsonSerializer serializer)
            {
                if(value==null){writer.WriteNull();return;}
                if(value.GetType()!=typeof(ReadOnlyCollection<byte>))throw new JsonSerializationException("The coverage converter accepts only ReadOnlyCollection<byte> values.");
                var bytes=(ReadOnlyCollection<byte>)value;writer.WriteStartArray();
                for(int i=0;i<bytes.Count;i++)writer.WriteRawValue(DecimalTokens[bytes[i]]);
                writer.WriteEndArray();
            }
            public override object ReadJson(JsonReader reader,Type objectType,object existingValue,JsonSerializer serializer)
                =>throw new NotSupportedException("This diagnostic converter is write-only.");
        }
        private sealed class CoverageOnlyContractResolver:DefaultContractResolver
        {
            private readonly JsonConverter converter;
            internal CoverageOnlyContractResolver(JsonConverter converter){this.converter=converter;}
            protected override JsonProperty CreateProperty(MemberInfo member,MemberSerialization memberSerialization)
            {
                var property=base.CreateProperty(member,memberSerialization);
                if(member.DeclaringType==typeof(TeamVisionSnapshot)&&member.Name=="Coverage")
                {
                    if(property.PropertyType!=typeof(IReadOnlyList<byte>))throw new JsonSerializationException("TeamVisionSnapshot.Coverage changed its declared type.");
                    property.Converter=converter;
                }
                return property;
            }
        }
        private static JsonSerializer CreateCoverageSerializer()
        {
            var converter=new ReadOnlyByteCollectionJsonConverter();
            var settings=new JsonSerializerSettings{ContractResolver=new CoverageOnlyContractResolver(converter)};
            settings.Converters.Add(converter);
            return JsonSerializer.Create(settings);
        }
        private static string SerializeWithCoverageConverter(JsonSerializer serializer,object value)
        {
            var text=new StringBuilder();
            using(var output=new StringWriter(text,CultureInfo.InvariantCulture))
            using(var writer=new JsonTextWriter(output){Formatting=Formatting.None})
            {
                serializer.Serialize(writer,value);writer.Flush();return output.ToString();
            }
        }
        [Test]
        public void ReadOnlyCoverageJsonConverterIsByteExactAndReadNeutralOnCurrentWorld()
        {
            var serializer=CreateCoverageSerializer();var converter=serializer.Converters.Single(x=>x.GetType()==typeof(ReadOnlyByteCollectionJsonConverter));
            Assert.IsTrue(converter.CanConvert(typeof(ReadOnlyCollection<byte>)));
            Assert.IsFalse(converter.CanConvert(typeof(byte[])));Assert.IsFalse(converter.CanConvert(typeof(IReadOnlyList<byte>)));
            Assert.IsFalse(converter.CanConvert(typeof(List<byte>)));
            var fullRange=Enumerable.Range(0,65536).Select(i=>(byte)(i&255)).ToArray();
            var fullMixed=Enumerable.Range(0,65536).Select(i=>(byte)((i*73+i/256+19)&255)).ToArray();
            var fullEdges=Enumerable.Range(0,65536).Select(i=>(byte)((i&1)==0?0:255)).ToArray();
            var cases=new[]{
                new{Name="empty",Value=Array.AsReadOnly(Array.Empty<byte>())},
                new{Name="all-256-byte-values",Value=Array.AsReadOnly(Enumerable.Range(0,256).Select(i=>(byte)i).ToArray())},
                new{Name="full-65536-range",Value=Array.AsReadOnly(fullRange)},
                new{Name="full-65536-mixed-pattern",Value=Array.AsReadOnly(fullMixed)},
                new{Name="full-65536-edge-pattern",Value=Array.AsReadOnly(fullEdges)}
            };
            foreach(var item in cases)Assert.AreEqual(JsonConvert.SerializeObject(item.Value),SerializeWithCoverageConverter(serializer,item.Value),item.Name+" JSON byte/order/value compatibility");
            var byteArray=(byte[])fullMixed.Clone();Assert.AreEqual(JsonConvert.SerializeObject(byteArray),SerializeWithCoverageConverter(serializer,byteArray),"byte[] remains on Json.NET defaults");

            var profile=PlayableProfile.Create(PlayableProfile.Default.CopyData(),new AiTestMap());
            var participants=Enumerable.Range(0,8).Select(i=>new OfflineParticipant("ai-"+i,i+1,i+1,OfflineControl.Ai)).ToArray();
            var config=((AiTestMap)profile.AuthoredMap).Configuration(profile,7109,participants);
            var genesis=new PlayableAuthorityTick(config,71);
            byte[] input;
            try
            {
                using var routes=new UnityHostRouteService();
                for(int i=0;!genesis.TryAdvance();i++)
                {
                    Assert.Less(i,512,"first native route barrier");
                    routes.Service(genesis,64);
                }
                input=genesis.CaptureBytes();
            }
            finally{genesis.Stop();}
            var authority=PlayableAuthorityTick.RestoreBytes(input,config);
            try
            {
                Assert.AreEqual(1,authority.Tick);
                CollectionAssert.AreEqual(input,authority.CaptureBytes(),"current world sorts and restores the same owned state");
                var domain=Get(authority,"domain");var beforeWorld=authority.CaptureBytes();var beforeFacts=PlayableWorldRestoreTests.Facts(domain,true);
                var beforeCheckpointRecords=authority.CaptureDiagnosticCheckpoints();var beforeBudgetRecords=authority.CaptureDiagnosticBudgets();
                var beforeCheckpoints=JsonConvert.SerializeObject(beforeCheckpointRecords);var beforeBudgets=JsonConvert.SerializeObject(beforeBudgetRecords);
                Assert.AreEqual(8,beforeCheckpointRecords.Length);Assert.AreEqual(8,beforeBudgetRecords.Length);
                var beforeViews=Enumerable.Range(0,8).Select(n=>authority.ParticipantView("ai-"+n)).ToArray();
                foreach(var view in beforeViews)
                {
                    Assert.NotNull(view.Vision,"every restored participant view has a vision snapshot");
                    Assert.AreEqual(65536,view.Vision.Coverage.Count,"every restored view exposes full 64KiB coverage");
                    Assert.AreEqual(typeof(ReadOnlyCollection<byte>),view.Vision.Coverage.GetType(),"coverage converter runtime type remains exact");
                }
                var beforeLegacyJson=JsonConvert.SerializeObject(beforeViews);var beforeConvertedJson=SerializeWithCoverageConverter(serializer,beforeViews);
                Assert.AreEqual(beforeLegacyJson,beforeConvertedJson,"all eight real restored views, including coverage, match prior JsonConvert output");

                var afterWorld=authority.CaptureBytes();var afterFacts=PlayableWorldRestoreTests.Facts(domain,true);
                var afterCheckpointRecords=authority.CaptureDiagnosticCheckpoints();var afterBudgetRecords=authority.CaptureDiagnosticBudgets();
                var afterCheckpoints=JsonConvert.SerializeObject(afterCheckpointRecords);var afterBudgets=JsonConvert.SerializeObject(afterBudgetRecords);
                Assert.AreEqual(8,afterCheckpointRecords.Length);Assert.AreEqual(8,afterBudgetRecords.Length);
                var afterViews=Enumerable.Range(0,8).Select(n=>authority.ParticipantView("ai-"+n)).ToArray();
                var afterLegacyJson=JsonConvert.SerializeObject(afterViews);var afterConvertedJson=SerializeWithCoverageConverter(serializer,afterViews);
                CollectionAssert.AreEqual(beforeWorld,afterWorld,"converter serialization preserves fresh world bytes");
                Assert.AreEqual(beforeFacts,afterFacts,"converter serialization preserves fresh independent authority facts");
                Assert.AreEqual(beforeCheckpoints,afterCheckpoints,"converter serialization preserves fresh all-owner checkpoints and receipts");
                Assert.AreEqual(beforeBudgets,afterBudgets,"converter serialization preserves fresh all-owner budgets");
                Assert.AreEqual(beforeLegacyJson,afterLegacyJson,"fresh default serialization of all participant views is unchanged");
                Assert.AreEqual(beforeConvertedJson,afterConvertedJson,"fresh converter serialization of all participant views is deterministic");
                Assert.AreEqual(afterLegacyJson,afterConvertedJson,"fresh post-read default and converter serialization match directly");
            }
            finally{authority.Stop();}
        }

    }
}
