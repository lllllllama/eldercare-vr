using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;

namespace PicoElderCare.Memory
{
    [Serializable]
    public sealed class MemoryRoom
    {
        public string id;
        public string name;
        public bool panorama;
        public List<MemoryHotspot> hotspots = new List<MemoryHotspot>();
    }

    [Serializable]
    public sealed class MemoryHotspot
    {
        public string targetRoom;
        public Vector3 direction;
    }

    public sealed class MemoryAlbum
    {
        public const int MaxRooms = 12;
        public const int MaxHotspots = 8;
        public const int MaxNameLength = 20;
        public const int MaxImageWidth = 4096;
        public const int MaxImageHeight = 2048;

        [Serializable]
        private sealed class RoomList
        {
            public List<MemoryRoom> rooms = new List<MemoryRoom>();
        }

        private readonly string _directory;
        private readonly string _catalogPath;
        private readonly RoomList _data;

        public MemoryAlbum(string directory)
        {
            _directory = directory;
            _catalogPath = Path.Combine(directory, "rooms.json");
            Directory.CreateDirectory(directory);
            _data = File.Exists(_catalogPath)
                ? JsonUtility.FromJson<RoomList>(File.ReadAllText(_catalogPath))
                : new RoomList();
            ValidateCatalog();
        }

        public IReadOnlyList<MemoryRoom> Rooms => _data.rooms;
        public string PhotoPath(MemoryRoom room) => Path.Combine(_directory, room.id + ".jpg");
        public MemoryRoom Find(string id) => _data.rooms.Find(room => room.id == id);

        public MemoryRoom Add(string name, bool panorama, byte[] jpeg)
        {
            if (Rooms.Count >= MaxRooms) throw new InvalidOperationException("相册已满，请先删除一个房间。");
            var room = new MemoryRoom { id = Guid.NewGuid().ToString("N"), name = CleanName(name), panorama = panorama };
            string path = PhotoPath(room);
            try
            {
                File.WriteAllBytes(path, jpeg);
                _data.rooms.Add(room);
                Save();
                return room;
            }
            catch
            {
                _data.rooms.Remove(room);
                TryDelete(path);
                throw;
            }
        }

        public void Rename(MemoryRoom room, string name)
        {
            string previous = room.name;
            room.name = CleanName(name);
            try { Save(); }
            catch { room.name = previous; throw; }
        }

        public void AddHotspot(MemoryRoom room, MemoryRoom target, Vector3 direction)
        {
            if (!room.panorama || room == target || Find(target.id) == null || direction.sqrMagnitude < 0.5f)
                throw new InvalidOperationException("请选择另一个房间并对准全景画面。");
            if (room.hotspots.Count >= MaxHotspots)
                throw new InvalidOperationException("切换点已满，请先删除一个。");
            var hotspot = new MemoryHotspot { targetRoom = target.id, direction = direction.normalized };
            room.hotspots.Add(hotspot);
            try { Save(); }
            catch { room.hotspots.Remove(hotspot); throw; }
        }

        public void RemoveHotspot(MemoryRoom room, MemoryHotspot hotspot)
        {
            int index = room.hotspots.IndexOf(hotspot);
            if (index < 0) return;
            room.hotspots.RemoveAt(index);
            try { Save(); }
            catch { room.hotspots.Insert(index, hotspot); throw; }
        }

        public void Remove(MemoryRoom room)
        {
            int index = _data.rooms.IndexOf(room);
            if (index < 0) return;
            var previousLinks = new Dictionary<MemoryRoom, List<MemoryHotspot>>();
            _data.rooms.RemoveAt(index);
            foreach (var other in _data.rooms)
            {
                var links = new List<MemoryHotspot>(other.hotspots);
                if (other.hotspots.RemoveAll(link => link.targetRoom == room.id) > 0)
                    previousLinks.Add(other, links);
            }

            try { Save(); }
            catch
            {
                _data.rooms.Insert(index, room);
                foreach (var entry in previousLinks) entry.Key.hotspots = entry.Value;
                throw;
            }

            TryDelete(PhotoPath(room));
        }

        private void ValidateCatalog()
        {
            if (_data?.rooms == null || _data.rooms.Count > MaxRooms)
                throw new InvalidDataException("无法读取家庭相册。");
            var ids = new HashSet<string>();
            foreach (var room in _data.rooms)
            {
                if (room == null || !Guid.TryParseExact(room.id, "N", out _) ||
                    !ids.Add(room.id) || string.IsNullOrWhiteSpace(room.name) || room.hotspots == null)
                    throw new InvalidDataException("无法读取家庭相册。");
                room.hotspots.RemoveAll(link => link == null || link.direction.sqrMagnitude < 0.5f);
            }
        }

        private void Save()
        {
            string temporary = _catalogPath + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonUtility.ToJson(_data, true));
                if (!File.Exists(_catalogPath))
                {
                    File.Move(temporary, _catalogPath);
                    return;
                }

                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        File.Replace(temporary, _catalogPath, null);
                        return;
                    }
                    catch (IOException) when (attempt < 2 && File.Exists(temporary) && File.Exists(_catalogPath))
                    {
                        Thread.Sleep(25 * (attempt + 1));
                    }
                }
            }
            finally { TryDelete(temporary); }
        }

        private static string CleanName(string name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
                throw new ArgumentException("请输入 1 到 20 个字符的房间名。");
            return name;
        }

        public static void TryDelete(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
