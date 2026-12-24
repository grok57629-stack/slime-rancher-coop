using HarmonyLib;
using SRMultiplayer.Networking;
using System;
using System.Collections.Generic;
using UnityEngine;
using MonomiPark.SlimeRancher.Regions;

namespace SRMultiplayer.Patches
{
    /// <summary>
    /// Only the player that owns a puddle slime runs its Update in co-op.
    /// Synced puddle slimes can reach this point after a region handover without
    /// a usable region binding or with destroyed slime entries in their cell
    /// index; IsSlimeDensityTooHigh/IsPlortDensityTooHigh then throw every frame
    /// because nextDensityCheck is never advanced. These patches repair what can
    /// be repaired and otherwise fail safe, and stop the per-frame exception loop.
    /// </summary>
    [HarmonyPatch(typeof(SlimeEatWater))]
    [HarmonyPatch("Update")]
    class SlimeEatWater_Update
    {
        private static readonly HashSet<int> loggedInstanceIds = new HashSet<int>();

        static bool Prefix(SlimeEatWater __instance)
        {
            if (!Globals.IsMultiplayer || Globals.HandlePacket) return true;

            var netActor = __instance.GetComponent<NetworkActor>();
            if (netActor == null || !netActor.IsLocal) return false;

            if (__instance.regionMember == null)
                __instance.regionMember = __instance.GetComponent<RegionMember>();
            if (__instance.objectsInCell == null)
                __instance.objectsInCell = new List<GameObject>();

            if (__instance.regionMember == null)
            {
                if (loggedInstanceIds.Add(__instance.GetInstanceID()))
                    SRMP.Log("[SlimeEatWater] Skipping update: no RegionMember (instance " + __instance.GetInstanceID() + ").");
                __instance.nextDensityCheck = Time.time + 2f;
                return false;
            }
            return true;
        }

        static Exception Finalizer(Exception __exception, SlimeEatWater __instance)
        {
            if (__exception is NullReferenceException || __exception is MissingReferenceException)
            {
                if (loggedInstanceIds.Add(__instance.GetInstanceID()))
                    SRMP.Log("[SlimeEatWater] Swallowed " + __exception.GetType().Name + " (instance " + __instance.GetInstanceID() + ").");
                __instance.nextDensityCheck = Time.time + 2f;
                if (__instance.objectsInCell != null) __instance.objectsInCell.Clear();
                return null;
            }
            return __exception;
        }
    }

    /// <summary>
    /// Null-safe reimplementation of the two density checks in co-op.
    /// </summary>
    internal static class SlimeEatWaterDensity
    {
        internal static bool Run(SlimeEatWater instance, ref bool result, bool slimes)
        {
            if (!Globals.IsMultiplayer || Globals.HandlePacket) return true;

            try
            {
                var list = instance.objectsInCell;
                if (list == null)
                {
                    list = new List<GameObject>();
                    instance.objectsInCell = list;
                }
                list.Clear();

                var regionMember = instance.regionMember;
                if (regionMember == null)
                {
                    regionMember = instance.GetComponent<RegionMember>();
                    instance.regionMember = regionMember;
                }
                if (regionMember == null)
                {
                    result = false;
                    return false;
                }

                if (slimes)
                    CellDirector.GetSlimes(regionMember, list);
                else
                    CellDirector.Get(Identifiable.Id.PUDDLE_PLORT, regionMember, list);

                float distance = slimes ? instance.slimeDensityDistance : instance.plortDensityDistance;
                float maxDistanceSquared = distance * distance;
                int max = slimes ? instance.CalcMaximumSlimeDensity() : instance.CalcMaximumPlortDensity();

                int count = 0;
                Vector3 selfPosition = instance.transform.position;
                for (int i = 0; i < list.Count; i++)
                {
                    if (count > max) break;
                    GameObject go = list[i];
                    if (go == null) continue;

                    Vector3 delta = go.transform.position - selfPosition;
                    if (delta.sqrMagnitude <= maxDistanceSquared)
                        count++;
                }

                list.Clear();
                result = count > max;
                return false;
            }
            catch (Exception)
            {
                if (instance.objectsInCell != null) instance.objectsInCell.Clear();
                result = false;
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(SlimeEatWater))]
    [HarmonyPatch("IsSlimeDensityTooHigh")]
    class SlimeEatWater_IsSlimeDensityTooHigh
    {
        static bool Prefix(SlimeEatWater __instance, ref bool __result)
        {
            return SlimeEatWaterDensity.Run(__instance, ref __result, true);
        }
    }

    [HarmonyPatch(typeof(SlimeEatWater))]
    [HarmonyPatch("IsPlortDensityTooHigh")]
    class SlimeEatWater_IsPlortDensityTooHigh
    {
        static bool Prefix(SlimeEatWater __instance, ref bool __result)
        {
            return SlimeEatWaterDensity.Run(__instance, ref __result, false);
        }
    }
}
