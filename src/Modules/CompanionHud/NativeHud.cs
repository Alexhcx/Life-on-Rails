/*
    Copyright (C) 2026 alexhcx

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.

    Contact: ale.df.hc@gmail.com
*/

using System;
using System.Collections;
using System.Reflection;
using UnderrailModFramework;

namespace CompanionHud
{
    // Underrail 1.3.1.2: ci3 owns a player panel (g) and a separate hover target (h).
    // A third dl5 gets native bars, tooltips, effects and hit testing without replacing either.
    internal sealed partial class NativeHud
    {
        private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly CompanionHudConfig _config;
        public readonly MethodInfo BuildRoot, UpdateRoot, ToggleHud, DrawPanel, HitTestPanel, LocalPosition;
        private readonly MethodInfo _screenPosition;
        public readonly FieldInfo PointY;
        public int RowOffset { get; private set; }
        private readonly FieldInfo _player, _controller, _scale, _face, _effects, _entity, _x, _height;
        private readonly ConstructorInfo _panelCtor, _pointCtor;
        private readonly MethodInfo _size, _move, _visible, _show, _enable, _parent, _children, _add, _remove, _hitTest;
        private readonly MethodInfo _setCharacter, _setEntity, _showLevelUp, _scaleEffects, _centerCamera;
        private readonly MethodInfo _target, _onClick, _centerPlayer, _addDoubleClick, _removeDoubleClick;
        private readonly Type _mouseHandler;

        public NativeHud(Assembly game, CompanionHudConfig config)
        {
            _config = config;
            Type root = game.GetType("ci3", true);
            Type panel = game.GetType("dl5", true);
            Type control = game.GetType("euz", true);
            Type frame = game.GetType("e6d", true);
            Type mouse = game.GetType("b25", true);
            Type entity = game.GetType("c5x", true);
            _mouseHandler = typeof(EventHandler<>).MakeGenericType(mouse);
            BuildRoot = Method(root, "c");
            UpdateRoot = Method(root, "ag5", frame);
            ToggleHud = Method(root, "b");
            DrawPanel = Method(panel, "iv", frame, game.GetType("cp9", true));
            Type mouseState = Method(frame, "b").ReturnType;
            HitTestPanel = Method(panel, "iz", mouseState);
            _hitTest = Method(control, "iz", mouseState);
            _player = Field(root, "g");
            _controller = Field(root, "f");
            _centerCamera = Method(_controller.FieldType, "ams", game.GetType("b0b", true), typeof(bool), typeof(float?));
            _panelCtor = panel.GetConstructor(Instance, null, new[] { typeof(float), typeof(bool), entity }, null);
            if (_panelCtor == null) throw new MissingMethodException("dl5", ".ctor");
            _face = Field(panel, "h");
            _scale = Field(panel, "f");
            _effects = Field(panel, "l");
            _entity = Field(panel, "aj");
            _scaleEffects = Method(_effects.FieldType, "a", typeof(float));
            _setCharacter = Method(panel, "a", game.GetType("efk", true));
            _setEntity = Method(panel, "a", entity);
            _showLevelUp = Method(panel, "a", typeof(bool));
            _target = Method(root, "q", typeof(object), mouse);
            _onClick = Method(panel, "c", _mouseHandler);
            _centerPlayer = Method(panel, "s", typeof(object), mouse);
            _addDoubleClick = Method(control, "i", _mouseHandler);
            _removeDoubleClick = Method(control, "q", _mouseHandler);
            LocalPosition = Method(control, "ah");
            _screenPosition = Method(control, "at");
            Type point = LocalPosition.ReturnType;
            _pointCtor = point.GetConstructor(new[] { typeof(int), typeof(int) });
            _x = Field(point, "X");
            PointY = Field(point, "Y");
            _size = Method(control, "a3");
            _height = Field(_size.ReturnType, "d");
            _move = Method(control, "g", point);
            _visible = Method(control, "aw");
            _show = Method(control, "o", typeof(bool));
            _enable = Method(control, "ze", typeof(bool));
            _parent = Method(control, "ag");
            _children = Method(control, "al");
            _add = Method(control, "aox", control);
            _remove = Method(control, "g", control);
        }

        private static MethodInfo Method(Type type, string name, params Type[] args)
        {
            MethodInfo method = type.GetMethod(name, Instance | BindingFlags.DeclaredOnly, null, args, null);
            if (method == null) throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static FieldInfo Field(Type type, string name)
        {
            FieldInfo field = type.GetField(name, Instance | BindingFlags.DeclaredOnly);
            if (field == null) throw new MissingFieldException(type.FullName, name);
            return field;
        }

        public object CreatePanel(object root)
        {
            float scale = (float)_scale.GetValue(_player.GetValue(root)) * _config.Scale;
            object panel = _panelCtor.Invoke(new object[] { scale, true, null });
            Hide(panel);
            _showLevelUp.Invoke(panel, new object[] { false });
            _scaleEffects.Invoke(_effects.GetValue(panel), new object[] { 0.75f * _config.Scale });
            _onClick.Invoke(panel, new object[] { Delegate.CreateDelegate(_mouseHandler, root, _target) });

            // The default double-click always goes to the player, even on the vanilla target panel.
            object face = _face.GetValue(panel);
            _removeDoubleClick.Invoke(face, new object[] { Delegate.CreateDelegate(_mouseHandler, panel, _centerPlayer) });
            _addDoubleClick.Invoke(face, new object[] { Delegate.CreateDelegate(_mouseHandler, this,
                Method(typeof(NativeHud), "CenterCompanion", typeof(object), typeof(object))) });
            _add.Invoke(root, new[] { panel });
            return panel;
        }

        private void CenterCompanion(object sender, object args)
        {
            object panel = _parent.Invoke(sender, null);
            object entity = _entity.GetValue(panel);
            if (entity == null) return;
            object root = _parent.Invoke(panel, null);
            _centerCamera.Invoke(_controller.GetValue(root), new object[] { entity, true, null });
        }

        public void Remove(object panel)
        {
            object root = _parent.Invoke(panel, null);
            if (root != null) _remove.Invoke(root, new[] { panel });
        }

        // Native hit testing includes invisible shield/psi bars and equipment warnings.
        public bool HitsVisibleControl(object panel, object mouse)
        {
            if (!(bool)_visible.Invoke(panel, null)) return false;
            foreach (object child in (IEnumerable)_children.Invoke(panel, null))
            {
                if ((bool)_visible.Invoke(child, null) && (bool)_hitTest.Invoke(child, new[] { mouse }))
                    return true;
            }
            return false;
        }

        public void Hide(object panel)
        {
            _show.Invoke(panel, new object[] { false });
            _enable.Invoke(panel, new object[] { false });
            _setEntity.Invoke(panel, new object[] { null });
            _setCharacter.Invoke(panel, new object[] { null });
        }

        public void Sync(object root, object panel, UnderrailGameApi game)
        {
            if (!ReferenceEquals(root, _parent.Invoke(panel, null))) return;
            object player = _player.GetValue(root);
            bool visible = (bool)_visible.Invoke(player, null);
            object entity = visible ? game.Companion.GetActiveCompanionEntity() : null;
            if (_text != null)
            {
                object anchor = visible ? (entity == null ? player : panel) : null;
                if (_statusPanel == null || _statusPanel.Target != anchor)
                    _statusPanel = anchor == null ? null : new WeakReference(anchor);
                _waiting = entity == null;
            }
            object character = game.GetCharacterFromAspect(game.Companion.GetAmcAspect(entity));
            if (character == null || game.IsCharacterDead(character))
            {
                if (_entity.GetValue(panel) != null) Hide(panel);
                return;
            }
            if (!ReferenceEquals(entity, _entity.GetValue(panel)))
            {
                _setCharacter.Invoke(panel, new[] { character });
                _setEntity.Invoke(panel, new[] { entity });
                _enable.Invoke(panel, new object[] { true });
                _show.Invoke(panel, new object[] { true });
            }
            PositionBelow(panel, player);
        }

        private int ContentBottom(object player)
        {
            // The panel's nominal height reserves space for a vehicle. Follow its visible contents instead.
            int bottom = 0;
            foreach (object child in (IEnumerable)_children.Invoke(player, null))
            {
                if (!(bool)_visible.Invoke(child, null)) continue;
                int y = (int)PointY.GetValue(LocalPosition.Invoke(child, null));
                bottom = Math.Max(bottom, y + (int)_height.GetValue(_size.Invoke(child, null)));
            }
            return bottom;
        }

        private void PositionBelow(object panel, object player)
        {
            int bottom = ContentBottom(player);
            object origin = LocalPosition.Invoke(player, null);
            int left = (int)_x.GetValue(origin);
            RowOffset = bottom + _config.Gap;
            int top = (int)PointY.GetValue(origin) + RowOffset;
            object position = LocalPosition.Invoke(panel, null);
            if ((int)_x.GetValue(position) != left || (int)PointY.GetValue(position) != top)
                _move.Invoke(panel, new[] { _pointCtor.Invoke(new object[] { left, top }) });
        }
    }
}
