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
using System.Collections.Generic;
using System.Reflection;
using UnderrailModFramework;

namespace AdvancedTatics
{
    internal sealed partial class SoldierApi
    {
        private CombatMovement _movementApi;
        private CombatMovement Movement { get { return _movementApi ?? (_movementApi = new CombatMovement(this)); } }

        private sealed partial class CombatMovement
        {
            private readonly UnderrailGameApi _game;
            private readonly MethodInfo _entity, _position, _facing, _vector, _angle, _behind, _detect, _detection;
            private readonly MethodInfo _point, _tileVector, _areaId, _tile, _move, _reachable, _width, _height, _contains, _distanceTo;
            private readonly FieldInfo _ai, _aiValue, _movement, _moveValue, _sizeX, _sizeY, _x, _y;
            private readonly ConstructorInfo _location;
            private readonly Type _set, _costs, _settings;

            internal CombatMovement(SoldierApi api)
            {
                _game = api._game;
                Type entity = api.Native("c5x"), body = api.Native("b0b"), area = api.Native("aud");
                Type movement = api.Native("ale"), aspect = api.Native("amc");
                _entity = Method(aspect, "a8");
                _position = Method(body, "acr");
                _facing = Method(body, "ao");
                _vector = Method(api.Native("d6e"), "b", _position.ReturnType);
                Type vector = _vector.ReturnType;
                _angle = Method(api.Native("bnx"), "a", vector, _facing.ReturnType, vector);
                _behind = Method(api.Native("bui"), "a", typeof(double));
                _ai = Field(entity, "t");
                _aiValue = Field(_ai.FieldType, "b");
                _detect = Method(api.Native("bm6"), "c", aspect);
                _detection = Method(api.Native("erl"), "f");
                _movement = Field(entity, "k");
                _moveValue = Field(_movement.FieldType, "b");
                _point = Method(api.Native("d6e"), "a", _position.ReturnType);
                Type point = _point.ReturnType;
                _distanceTo = Method(api.Native("bnx"), "a", point, body);
                _x = Field(point, "X");
                _y = Field(point, "Y");
                _tileVector = Method(api.Native("bfb"), "b", point);
                _areaId = Method(area, "c");
                _tile = Method(area, "a", point);
                _move = Method(movement, "a", api.Native("ak1"), typeof(double), typeof(int), typeof(int), typeof(bool));
                _set = typeof(HashSet<>).MakeGenericType(point);
                _costs = typeof(Dictionary<,>).MakeGenericType(point, typeof(int));
                _settings = api.Native("d25");
                _sizeX = Field(_settings, "f");
                _sizeY = Field(_settings, "g");
                _width = Method(api.Native("dd5"), "b", entity);
                _height = Method(api.Native("bpv"), "a", entity);
                _reachable = Method(api.Native("g8"), "b", movement, _set, _costs, typeof(int), area,
                    point, point, typeof(int), typeof(int), _settings, typeof(bool));
                Type location = api.Native("r0");
                _location = location.GetConstructor(Instance, null, new[] { typeof(int), vector }, null);
                _contains = Method(typeof(HashSet<>).MakeGenericType(location), "Contains", location);
            }

            private object Entity(object aspect) { return _entity.Invoke(aspect, null); }
            internal object Position(object entity) { return _vector.Invoke(null, new[] { _position.Invoke(entity, null) }); }

            internal bool Undetected(AiTargetEvaluation eval, AiTargetCandidate target)
            {
                if (!_game.Companion.IsCharacterInStealth(eval.AttackerEfk)) return false;
                object ai = _aiValue.GetValue(_ai.GetValue(Entity(target.TargetAmc)));
                object detection = ai == null ? null : _detect.Invoke(ai, new[] { eval.AttackerAmc });
                return detection == null || Convert.ToInt32(_detection.Invoke(detection, null)) != 3;
            }

            // Match the rear arc used by Cut-Throat at impact, including diagonal facings.
            private bool Behind(object victim, object point)
            {
                object angle = _angle.Invoke(null, new[] { Position(victim), _facing.Invoke(victim, null), point });
                return (bool)_behind.Invoke(null, new[] { angle });
            }

            internal bool InPosition(AiTargetEvaluation eval, AiTargetCandidate target)
            {
                return target.Distance <= 1.415d && Behind(Entity(target.TargetAmc), Position(Entity(eval.AttackerAmc)));
            }

            internal bool Reachable(AiTargetEvaluation eval, AiTargetCandidate target, int mp)
            {
                object movement;
                return FindTile(eval, target, mp, out movement) != null;
            }

            internal object Move(AiTargetEvaluation eval, AiTargetCandidate target, int mp)
            {
                object movement;
                object tile = FindTile(eval, target, mp, out movement);
                if (tile == null) return null;
                return _move.Invoke(movement, new object[] { tile, 0d, 1, 0, true });
            }

            private object FindTile(AiTargetEvaluation eval, AiTargetCandidate target, int mp, out object movement)
            {
                movement = null;
                // Keep the native search local and use movement points only. g8 also
                // visits the first step beyond its budget; reject negative balances.
                mp = Math.Min(mp, 80);
                if (mp < 10 || target.Distance > mp / 10d + 1.415d) return null;
                object actor = Entity(eval.AttackerAmc), victim = Entity(target.TargetAmc);
                object area = _game.Companion.GetEntityArea(actor);
                if (area == null || area != _game.Companion.GetEntityArea(victim)) return null;
                object controlled = Method(eval.AiProps.GetType(), "get_Item", typeof(string))
                    .Invoke(eval.AiProps, new object[] { "ControlledTiles" });
                if (controlled == null) return null;
                object id = _areaId.Invoke(area, null);
                object origin;
                var balances = ReachableTiles(actor, area, id, mp, out movement, out origin);
                if (balances == null) return null;
                object destination = _point.Invoke(null, new[] { _position.Invoke(victim, null) });
                int best = -1;
                object result = null;
                foreach (DictionaryEntry entry in balances)
                {
                    object point = entry.Key;
                    if ((int)entry.Value <= best || point.Equals(origin) || point.Equals(destination) ||
                        Math.Abs((int)_x.GetValue(point) - (int)_x.GetValue(destination)) > 1 ||
                        Math.Abs((int)_y.GetValue(point) - (int)_y.GetValue(destination)) > 1) continue;
                    object vector = _tileVector.Invoke(null, new[] { point });
                    if (!Behind(victim, vector) ||
                        !(bool)_contains.Invoke(controlled, new[] { _location.Invoke(new[] { id, vector }) })) continue;
                    best = (int)entry.Value;
                    result = _tile.Invoke(area, new[] { point });
                }
                return result;
            }

            private IDictionary ReachableTiles(object actor, object area, object id, int budget,
                out object movement, out object origin)
            {
                origin = _point.Invoke(null, new[] { _position.Invoke(actor, null) });
                object accessor = _movement.GetValue(actor);
                movement = accessor == null ? null : _moveValue.GetValue(accessor);
                if (movement == null) return null;
                object settings = Activator.CreateInstance(_settings, true);
                _sizeX.SetValue(settings, _width.Invoke(null, new[] { actor }));
                _sizeY.SetValue(settings, _height.Invoke(null, new[] { actor }));
                var balances = (IDictionary)Activator.CreateInstance(_costs);
                _reachable.Invoke(null, new object[] { movement, Activator.CreateInstance(_set), balances,
                    id, area, origin, origin, Math.Max(8, budget / 10), budget, settings, false });
                return balances;
            }
        }
    }
}
