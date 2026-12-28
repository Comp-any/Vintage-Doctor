using System;
using System.Collections;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

// A mod that leaves things behind on purpose, for the doctor's "sick server" test: creatures that never go, listeners
// asked for again and again, listeners of machines that are gone, a big list in the save, a saved class whose fields
// don't start at zero, map marks of a player who doesn't exist, a translation with the wrong places for values, and
// data that is thrown away just before the closing world is saved.
namespace DoctorLeaky
{
    public class LeakyRaider : EntityAgent { }

    /// <summary>A machine that was never put in the world, as one that was broken looks to the game.</summary>
    public class LeakyMachine : BlockEntity
    {
        public int Turns;
        public void Turn(float dt) => Turns++;
    }

    [ProtoContract]
    public class LeakyNotes
    {
        [ProtoMember(1)] public int Level = 3;
        [ProtoMember(2)] public bool On = true;
        [ProtoMember(3)] public List<string> Names = new List<string> { "first" };
        [ProtoMember(4)] public int Fine;
        [ProtoMember(5, IsRequired = true)] public int AlsoFine = 7;
    }

    public class DoctorLeakySystem : ModSystem
    {
        ICoreServerAPI sapi;
        List<string> ledger = new List<string> { "one" };

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override void Start(ICoreAPI api) => api.RegisterEntity("DoctorLeakyRaider", typeof(LeakyRaider));

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            int raiders = 0, listeners = 0;
            bool once = false;
            api.Event.GameWorldSave += Save;
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => api.Event.RegisterGameTickListener(_ =>
            {
                if (!once)
                {
                    once = true;
                    api.WorldManager.SaveGame.StoreData("doctorleaky-ledger", new byte[1500000]);
                    for (int i = 0; i < 12; i++) api.Event.RegisterGameTickListener(new LeakyMachine { Pos = new BlockPos(1000 + i, 100, 1000) }.Turn, 1000);
                    Marks();
                }
                if (raiders < 300) for (int i = 0; i < 3; i++, raiders++) Raid();
                if (listeners < 1500) for (int i = 0; i < 10; i++) { int n = listeners++; api.Event.RegisterGameTickListener(dt => { if (dt < 0) Mod.Logger.Notification("{0}", n); }, 5000); }
            }, 250));
        }

        void Raid()
        {
            Entity e = sapi.World.ClassRegistry.CreateEntity(sapi.World.GetEntityType(new AssetLocation("doctorleaky:raider")));
            EntityPos at = sapi.World.DefaultSpawnPosition;
            // Always the same spot, in the middle of four blocks.
            e.Pos.SetPos(Math.Floor(at.X / 4) * 4 + 2, Math.Floor(at.Y / 4) * 4 + 2, Math.Floor(at.Z / 4) * 4 + 2);
            try { e.GetType().GetProperty("ServerPos")?.GetValue(e)?.GetType().GetMethod("SetFrom", new[] { typeof(EntityPos) })?.Invoke(e.GetType().GetProperty("ServerPos").GetValue(e), new object[] { e.Pos }); } catch { }
            sapi.World.SpawnEntity(e);
        }

        /// <summary>Marks for a player who has never been here, put straight into the game's list, as mods do.</summary>
        void Marks()
        {
            object map = sapi.ModLoader.GetModSystem("Vintagestory.GameContent.WorldMapManager");
            foreach (object layer in (IEnumerable)map.GetType().GetField("MapLayers").GetValue(map))
            {
                if (layer.GetType().Name != "WaypointMapLayer") continue;
                var list = (IList)layer.GetType().GetField("Waypoints").GetValue(layer);
                Type type = list.GetType().GetGenericArguments()[0];
                for (int i = 0; i < 3; i++)
                {
                    object mark = Activator.CreateInstance(type);
                    type.GetField("Title").SetValue(mark, "Leaky camp " + i);
                    type.GetField("OwningPlayerUid").SetValue(mark, "doctorleaky-nobody");
                    type.GetField("Position").SetValue(mark, new Vec3d(sapi.World.DefaultSpawnPosition.X + 10 + i, 110, sapi.World.DefaultSpawnPosition.Z));
                    list.Add(mark);
                }
                sapi.Logger.Notification("[doctorleaky] made 3 marks for nobody");
            }
        }

        void Save()
        {
            sapi.Logger.Notification("[doctorleaky] the world is being saved, the ledger has " + (ledger == null ? "gone" : ledger.Count + " line(s)"));
            if (ledger != null) sapi.WorldManager.SaveGame.StoreData("doctorleaky-lines", ledger);
        }

        public override void Dispose()
        {
            sapi?.Logger.Notification("[doctorleaky] clearing up");
            ledger = null;
        }
    }

    /// <summary>The same done right: what it has is stored before it is cleared, so the doctor must leave it alone.</summary>
    public class DoctorTidySystem : ModSystem
    {
        ICoreServerAPI sapi;
        List<string> tidy = new List<string>();

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override void StartServerSide(ICoreServerAPI api) { sapi = api; api.Event.GameWorldSave += Keep; }
        void Keep() { if (tidy != null) sapi.WorldManager.SaveGame.StoreData("doctorleaky-tidy", tidy); }
        public override void Dispose() { if (sapi != null) Keep(); tidy = null; }
    }
}
