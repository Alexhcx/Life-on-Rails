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
using System.Reflection;
using UnderrailModFramework;

namespace CompanionHud
{
    internal sealed partial class NativeHud
    {
        private WeakReference _statusPanel;
        private bool _waiting;
        private StatusText _text;

        internal void EnableStatus(Assembly game)
        {
            if (_config.ShowCompanionStance || _config.ShowCompanionTarget ||
                _config.ShowCompanionAction || _config.ShowWaitingCompanion)
                _text = new StatusText(game, _config);
        }

        internal void DisableStatus() { _text = null; }

        // Draw in the panel's own pass so windows still cover the labels and no
        // invisible control can intercept inventory clicks or world targeting.
        internal void DrawStatus(object panel, object renderer, UnderrailGameApi game)
        {
            if (_text == null || _statusPanel == null || _statusPanel.Target != panel ||
                !(bool)_visible.Invoke(panel, null)) return;
            if (_waiting && !_config.ShowWaitingCompanion) return;
            object entity = _waiting ? game.Companion.GetWaitingCompanionEntity() : _entity.GetValue(panel);
            if (entity == null) return;
            object origin = _screenPosition.Invoke(panel, null);
            int left = (int)_x.GetValue(origin);
            int top = (int)PointY.GetValue(origin) + ContentBottom(panel);
            _text.Draw(renderer, left + 2, top + (_waiting ? _config.Gap : 3), game, entity, _waiting);
        }
    }

    internal sealed class StatusText
    {
        private readonly CompanionHudConfig _config;
        private readonly CompanionActions _actions;
        private readonly FieldInfo _resources;
        private readonly MethodInfo _batch, _draw, _resource, _measure;
        private readonly ConstructorInfo _vector, _color;
        private readonly PropertyInfo _lineHeight, _characters;
        private readonly FieldInfo _width;
        private readonly string _fontKey;
        private readonly object _red, _blue, _green, _grey, _yellow, _orange, _purple, _darkRed, _white, _black;
        private object _font, _canvas;
        private int _height;

        internal StatusText(Assembly game, CompanionHudConfig config)
        {
            _config = config;
            _actions = new CompanionActions(game);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            Type renderer = game.GetType("cp9", true);
            _resources = renderer.GetField("a", flags);
            _batch = renderer.GetMethod("b", flags, null, Type.EmptyTypes, null);
            _draw = _batch.ReturnType.GetMethod("xb", flags);
            var args = _draw.GetParameters();
            Type font = args[0].ParameterType;
            _vector = args[2].ParameterType.GetConstructor(new[] { typeof(float), typeof(float) });
            _width = args[2].ParameterType.GetField("X");
            _color = args[3].ParameterType.GetConstructor(new[] { typeof(int), typeof(int), typeof(int) }) ??
                args[3].ParameterType.GetConstructor(new[] { typeof(byte), typeof(byte), typeof(byte) });
            _lineHeight = font.GetProperty("LineSpacing");
            _characters = font.GetProperty("Characters");
            _measure = font.GetMethod("MeasureString", new[] { typeof(string) });
            _resource = _resources.FieldType.GetMethod("GetResource", flags).MakeGenericMethod(font);
            _fontKey = (string)game.GetType("egg", true).GetField("t", BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            _red = Color(255, 141, 125); _blue = Color(131, 202, 255);
            _green = Color(145, 228, 156); _grey = Color(202, 210, 221);
            _yellow = Color(255, 220, 105); _orange = Color(255, 160, 73);
            _purple = Color(211, 170, 255); _darkRed = Color(223, 90, 94);
            _white = Color(235, 239, 242); _black = Color(0, 0, 0);
        }

        private object Color(byte r, byte g, byte b)
        {
            return _color.Invoke(new object[] { r, g, b });
        }

        private int Width(string text)
        {
            return (int)(float)_width.GetValue(_measure.Invoke(_font, new object[] { text }));
        }

        private string Fit(string value, int limit = 180)
        {
            var glyphs = (System.Collections.Generic.ICollection<char>)_characters.GetValue(_font, null);
            char[] chars = value.Substring(0, Math.Min(value.Length, 40)).ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (char.IsControl(chars[i]) || !glyphs.Contains(chars[i])) chars[i] = '?';
            string text = new string(chars);
            if (text.Length == value.Length && Width(text) <= limit) return text;
            while (text.Length > 0 && Width(text + "...") > limit) text = text.Substring(0, text.Length - 1);
            return text + "...";
        }

        private int Write(int x, int y, string text, object color)
        {
            for (int shadow = 1; shadow >= 0; shadow--)
            {
                object point = _vector.Invoke(new object[] { (float)(x + shadow), (float)(y + shadow) });
                _draw.Invoke(_canvas, new[] { _font, text, point, shadow == 1 ? _black : color });
            }
            return x + Width(text);
        }

        internal void Draw(object renderer, int x, int y, UnderrailGameApi game, object entity, bool waiting)
        {
            var c = game.Companion;
            object character = game.GetCharacterFromAspect(c.GetAmcAspect(entity));
            if (character == null || game.IsCharacterDead(character)) return;
            if (!waiting && !_config.ShowCompanionStance && !game.IsInCombat()) return;
            _canvas = _batch.Invoke(renderer, null);
            _font = _resource.Invoke(_resources.GetValue(renderer), new object[] { _fontKey, null });
            try
            {
                if (_font != null && _canvas != null) DrawRows(x, y, game, entity, character, waiting);
            }
            finally { _canvas = _font = null; }
        }

        private void DrawRows(int x, int y, UnderrailGameApi game, object entity, object character, bool waiting)
        {
            var c = game.Companion;
            _height = (int)_lineHeight.GetValue(_font, null) + 1;
            if (waiting)
            {
                Write(x, y, Fit(game.GetCharacterName(character)) + "  /  Waiting", _grey);
                return;
            }
            bool combat = game.IsInCombat(), passive = game.IsCharacterPassive(character);
            bool recall = combat && c.IsCompanionRecalled();
            bool fear = c.IsCharacterFeared(character), disabled = c.IsCharacterIncapacitated(character);
            if (_config.ShowCompanionStance)
            {
                int next = Write(x, y, Fit(game.GetCharacterName(character), 90) + "  Lv. " + c.GetCharacterLevel(character) + "   ", _white);
                next = Write(next, y, passive ? "Passive" : "Aggressive", passive ? _blue : _red);
                next = Write(next, y, "  /  ", _grey);
                if (disabled) Write(next, y, "Incapacitated", _darkRed);
                else if (fear) Write(next, y, "Panicking", _orange);
                else if (recall) Write(next, y, "Retreating", _yellow);
                else
                {
                    next = Write(next, y, "Following", _green);
                    if (c.IsCharacterInStealth(character)) Write(next, y, "  Stealth", _purple);
                }
                y += _height;
            }
            if (!combat) return;
            if (_config.ShowCompanionTarget && !passive && !recall && !disabled && !fear)
            {
                object target = game.Ai.GetVisiblePrimaryTarget(entity);
                if (target != null)
                {
                    int next = Write(x, y, "Target: ", _grey);
                    Write(next, y, Fit(game.GetCharacterName(game.GetCharacterFromAspect(target))), _white);
                    y += _height;
                }
            }
            if (!_config.ShowCompanionAction) return;
            object action = c.CurrentAction(entity);
            string label = null;
            if (!disabled && action != null && _actions.State(action) == 1)
            {
                label = _actions.Describe(action, c);
                if (fear) label = label == "Moving" ? "Fleeing" : null;
                else if (recall) label = label == "Moving" ? "Returning" : null;
            }
            if (label != null) Write(Write(x, y, "Action: ", _grey), y, label, _white);
        }
    }
}
