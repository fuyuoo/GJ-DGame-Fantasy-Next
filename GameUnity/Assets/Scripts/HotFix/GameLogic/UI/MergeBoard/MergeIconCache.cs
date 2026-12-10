using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的图标缓存：格子棋子图标与飞行图标按地址同步加载并缓存，新棋子落地当帧就有图（spec #118 Q11）。
    /// 加载失败的地址缓存为空，不重试。棋盘页持有，关闭时 <see cref="Dispose"/> 卸载。
    /// </summary>
    internal sealed class MergeIconCache : IDisposable
    {
        private readonly Dictionary<string, Sprite> m_sprites = new();

        /// <summary>地址对应的图标；加载失败为空。</summary>
        public Sprite Get(string location)
        {
            if (!m_sprites.TryGetValue(location, out var sprite))
                m_sprites[location] = sprite = GameModule.ResourceModule.LoadAsset<Sprite>(location);
            return sprite;
        }

        /// <summary>卸载缓存的图标。</summary>
        public void Dispose()
        {
            foreach (var sprite in m_sprites.Values)
            {
                if (sprite != null)
                    GameModule.ResourceModule.UnloadAsset(sprite);
            }
            m_sprites.Clear();
        }
    }
}
