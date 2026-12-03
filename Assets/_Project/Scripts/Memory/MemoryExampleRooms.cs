using System;
using System.Collections.Generic;
using UnityEngine;

namespace PicoElderCare.Memory
{
    public static class MemoryExampleRooms
    {
        private const string Living = "01-Living-Room";
        private const string Kitchen = "02-Kitchen-Dining";
        private const string Bedroom = "03-Bedroom";

        public static IReadOnlyList<MemoryRoom> Rooms { get; } = Array.AsReadOnly(new[]
        {
            new MemoryRoom
            {
                id = Living, name = "客厅", panorama = true,
                hotspots = { Link(Kitchen, -27f), Link(Bedroom, 36f) }
            },
            new MemoryRoom
            {
                id = Kitchen, name = "厨房餐厅", panorama = true,
                hotspots = { Link(Living, -31f), Link(Bedroom, 34f) }
            },
            new MemoryRoom
            {
                id = Bedroom, name = "卧室", panorama = true,
                hotspots = { Link(Living, -24f), Link(Kitchen, 29f) }
            }
        });

        public static MemoryRoom Find(string id)
        {
            foreach (var room in Rooms)
                if (room.id == id) return room;
            return null;
        }

        private static MemoryHotspot Link(string targetRoom, float yaw)
        {
            return new MemoryHotspot
            {
                targetRoom = targetRoom,
                direction = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward
            };
        }
    }
}
