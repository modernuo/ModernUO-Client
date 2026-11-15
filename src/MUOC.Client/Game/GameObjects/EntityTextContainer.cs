// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Configuration;
using MUOC.Renderer;
using MUOC.Utility.Collections;
using Microsoft.Xna.Framework;

namespace MUOC.Game.GameObjects
{
    // Not a LinkedObject: the list links live on TextObject, so world objects carry no list fields (owner item 5, 2026-11-07).
    internal class TextContainer
    {
        public int Size,
            MaxSize = 5;

        /// <summary>W5: bumped when a text is added or the container cleared (GameObject.TextAllExpired caches on it).</summary>
        public uint Version;

        /// <summary>The oldest text; newer ones follow through <see cref="TextObject.Next"/>.</summary>
        public TextObject Items;

        public bool IsEmpty => Items == null;

        public void Add(TextObject obj)
        {
            Version++;
            PushToBack(obj);

            if (Size >= MaxSize)
            {
                Items?.Destroy();
                Remove(Items);
            }
            else
            {
                Size++;
            }
        }

        public void Clear()
        {
            Version++;
            TextObject item = Items;
            Items = null;

            while (item != null)
            {
                TextObject next = item.Next;
                item.Next = null;
                item.Destroy();
                Remove(item);

                item = next;
            }

            Size = 0;
        }

        private void PushToBack(TextObject item)
        {
            if (item == null)
            {
                return;
            }

            Remove(item);

            if (Items == null)
            {
                Items = item;
            }
            else
            {
                TextObject last = Items;

                while (last.Next != null)
                {
                    last = last.Next;
                }

                last.Next = item;
                item.Next = null;
                item.Previous = last;
            }
        }

        private void Remove(TextObject item)
        {
            if (item == null)
            {
                return;
            }

            if (item == Items)
            {
                Items = Items.Next;

                if (Items != null)
                {
                    Items.Previous = null;
                }
            }
            else
            {
                if (item.Previous != null)
                {
                    item.Previous.Next = item.Next;
                }

                if (item.Next != null)
                {
                    item.Next.Previous = item.Previous;
                }
            }

            item.Next = null;
            item.Previous = null;
        }
    }

    internal class OverheadDamage
    {
        private const int DAMAGE_Y_MOVING_TIME = 25;
        private readonly Deque<TextObject> _messages;
        private Rectangle _rectangle;
        private readonly World _world;

        public OverheadDamage(World world, GameObject parent)
        {
            _world = world;
            SetParent(parent);
            _messages = new Deque<TextObject>();
        }

        public GameObject Parent { get; private set; }
        public bool IsDestroyed { get; private set; }
        public bool IsEmpty => _messages.Count == 0;

        // item_pool: the parent's Incarnation when it became the parent; an entity's changes only when the pool reuses it
        private uint _parentIncarnation;

        /// <summary>item_pool: the parent object was reused for another item since (WorldTextManager then sets the live one).</summary>
        public bool ParentReused => Parent != null && Parent.Incarnation != _parentIncarnation;

        public void SetParent(GameObject parent)
        {
            Parent = parent;
            _parentIncarnation = parent?.Incarnation ?? 0;
        }

        public void Add(int damage)
        {
            Parent?.AddDamage(damage);

            TextObject text_obj = TextObject.Create(_world);

            string dmgString = damage.ToString();

            if (ProfileManager.CurrentProfile.ShowDPSWithDamageNumbers && Parent != null)
                dmgString += $" (DPS: {Parent.GetCurrentDPS()})";

            text_obj.RenderedText = RenderedText.Create(
                dmgString,
                (ushort)(ReferenceEquals(Parent, _world.Player) ? 0x0034 : 0x0021),
                3,
                false
            );

            text_obj.Time = Time.Ticks + 1500;

            _messages.AddToFront(text_obj);

            if (_messages.Count > 10)
            {
                _messages.RemoveFromBack()?.Destroy();
            }
        }

        public void Update()
        {
            if (IsDestroyed)
            {
                return;
            }

            _rectangle.Width = 0;

            for (int i = 0; i < _messages.Count; i++)
            {
                TextObject c = _messages[i];

                float delta = c.Time - Time.Ticks;

                if (c.SecondTime < Time.Ticks)
                {
                    c.OffsetY += 1;
                    c.SecondTime = Time.Ticks + DAMAGE_Y_MOVING_TIME;
                }

                if (delta <= 0)
                {
                    _rectangle.Height -= c.RenderedText?.Height ?? 0;
                    c.Destroy();
                    _messages.RemoveAt(i--);
                }
                //else if (delta < 250)
                //    c.Alpha = 1f - delta / 250;
                else if (c.RenderedText != null)
                {
                    if (_rectangle.Width < c.RenderedText.Width)
                    {
                        _rectangle.Width = c.RenderedText.Width;
                    }
                }
            }
        }

        public void Draw(UltimaBatcher2D batcher, float layerDepth)
        {
            if (IsDestroyed || _messages.Count == 0)
            {
                return;
            }

            int offY = 0;

            Point p = new Point();

            if (Parent != null)
            {
                p.X += Parent.RealScreenPosition.X;
                p.Y += Parent.RealScreenPosition.Y;

                _rectangle.X = Parent.RealScreenPosition.X;
                _rectangle.Y = Parent.RealScreenPosition.Y;

                if (Parent is Mobile m)
                {
                    if (m.IsGargoyle && m.IsFlying)
                    {
                        offY += 22;
                    }
                    else if (!m.IsMounted)
                    {
                        offY = -22;
                    }

                    Client.Game.UO.Animations.GetAnimationDimensions(
                        m.AnimIndex,
                        m.GetGraphicForAnimation(),
                        /*(byte) m.GetDirectionForAnimation()*/
                        0,
                        /*Mobile.GetGroupForAnimation(m, isParent:true)*/
                        0,
                        m.IsMounted,
                        /*(byte) m.AnimIndex*/
                        0,
                        out int centerX,
                        out int centerY,
                        out int width,
                        out int height
                    );

                    Vector3 offset = m.Offset;
                    p.X += (int)offset.X + 22;
                    p.Y += (int)(offset.Y - offset.Z - (height + centerY + 8));
                }
                else
                {
                    ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(Parent.Graphic);

                    if (artInfo.Texture != null)
                    {
                        p.X += 22;
                        int yValue = artInfo.UV.Height >> 1;

                        if (Parent is Item it)
                        {
                            if (it.IsCorpse)
                            {
                                offY = -22;
                            }
                        }
                        else if (Parent is Static || Parent is Multi)
                        {
                            offY = -44;
                        }

                        p.Y -= yValue;
                    }
                }
            }

            p = Client.Game.Scene.Camera.WorldToScreen(p, true);

            foreach (TextObject item in _messages)
            {
                if (item.IsDestroyed || item.RenderedText == null || item.RenderedText.IsDestroyed)
                {
                    continue;
                }

                item.X = p.X - (item.RenderedText.Width >> 1);
                item.Y = p.Y - offY - item.RenderedText.Height - item.OffsetY;

                item.RenderedText.Draw(batcher, item.X, item.Y, layerDepth, item.Alpha / 255f);
                offY += item.RenderedText.Height;
            }
        }

        public void Destroy()
        {
            if (IsDestroyed)
            {
                return;
            }

            IsDestroyed = true;

            foreach (TextObject item in _messages)
            {
                item.Destroy();
            }

            _messages.Clear();
        }
    }
}
