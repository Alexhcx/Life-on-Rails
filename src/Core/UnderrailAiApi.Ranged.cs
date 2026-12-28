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

namespace UnderrailModFramework
{
    public sealed partial class UnderrailAiApi
    {
        public MethodInfo CheckTargetExecuteMethod { get; private set; }

        private MethodInfo _weaponRange, _weaponSubtype, _ammoType, _targetLight, _nightVision;
        private MethodInfo _isThreatened, _shotModifiers, _shotPreview;
        private FieldInfo _hitChance, _movementPoints, _immobilized;
        private MethodInfo _nearbyTiles, _tilePoint, _pointDistance, _entityCenter, _toPoint, _areaId;
        private ConstructorInfo _locationCtor, _vectorCtor;
        private FieldInfo _pointX, _pointY;
        private MethodInfo _containsLocation, _setTacticProperty;
        private bool _reportedPreviewError;

        private static MethodInfo RequireMethod(Type type, string name, params Type[] parameters)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo method = type.GetMethod(name, flags, null, parameters, null);
            Req(type.Name + "::" + name, method);
            return method;
        }

        private void ResolveRangedMethods()
        {
            const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                _weaponRange = RequireMethod(ReqType("bke"), "ad");
                _weaponSubtype = RequireMethod(ReqType("bke"), "ae");
                Type amc = ReqType("amc"), efk = ReqType("efk"), weapon = ReqType("cd1");
                _ammoType = RequireMethod(weapon, "a");
                _targetLight = RequireMethod(ReqType("c5x"), "l");
                _nightVision = RequireMethod(efk, "aq");
                _isThreatened = RequireMethod(ReqType("awq"), "f", amc);
                _shotModifiers = RequireMethod(ReqType("awq"), "a", amc, amc, weapon, typeof(bool?));
                _shotPreview = RequireMethod(ReqType("euf"), "a", efk, efk, typeof(double), typeof(double),
                    typeof(bool), _ammoType.ReturnType, typeof(bool), typeof(double), _shotModifiers.ReturnType, weapon, typeof(int?));
                _hitChance = _shotPreview.ReturnType.GetField("a", fields);
                Req("bg3::a", _hitChance);
            }
            catch (Exception ex)
            {
                _hitChance = null;
                _logger.Warn("Ranged hit previews unavailable: " + ex.Message);
            }

            try
            {
                Req("weapon range", _weaponRange);
                Req("weapon subtype", _weaponSubtype);
                _movementPoints = ReqType("d4n").GetField("d", fields);
                _immobilized = ReqType("cbg").GetField("b", fields);
                Req("d4n::d", _movementPoints);
                Req("cbg::b", _immobilized);
                _entityCenter = RequireMethod(ReqType("b0b"), "aj");
                _toPoint = RequireMethod(ReqType("d6e"), "a", _entityCenter.ReturnType);
                Type point = _toPoint.ReturnType, area = ReqType("aud"), location = ReqType("r0");
                _areaId = RequireMethod(area, "c");
                _nearbyTiles = RequireMethod(ReqType("g8"), "a", ReqType("ale"), area, point, point,
                    typeof(int), typeof(int), typeof(bool));
                _tilePoint = RequireMethod(ReqType("ak1"), "n");
                _pointDistance = RequireMethod(ReqType("bnx"), "a", point, ReqType("b0b"));
                _pointX = point.GetField("X");
                _pointY = point.GetField("Y");
                Type vector = location.GetField("a", fields).FieldType;
                _vectorCtor = vector.GetConstructor(new[] { typeof(float), typeof(float) });
                _locationCtor = location.GetConstructor(fields, null, new[] { typeof(int), vector }, null);
                _containsLocation = RequireMethod(typeof(HashSet<>).MakeGenericType(location), "Contains", location);
                _setTacticProperty = RequireMethod(_e1kGetPropsMethod.ReturnType, "set_Item", typeof(string), typeof(object));
                Req("Point.X", _pointX);
                Req("Point.Y", _pointY);
                Req("Vector2 constructor", _vectorCtor);
                Req("r0 constructor", _locationCtor);
                CheckTargetExecuteMethod = RequireMethod(ReqType("cf4"), "f7");
            }
            catch (Exception ex)
            {
                _logger.Warn("Ranged retreat unavailable: " + ex.Message);
            }
        }

        // Match the normal weapon preview in dka::b. No attack, ammo expenditure or hit roll.
        public double? GetRangedHitChance(AiTargetEvaluation eval, AiTargetCandidate target)
        {
            if (_hitChance == null || !target.IsVisible) return null;
            try
            {
                object weapon = _getActiveWeapon.Invoke(_getCombatStats.Invoke(eval.AttackerEfk, null), null);
                object definition = _getWeaponDefinition.Invoke(weapon, null);
                if (target.Distance > (float)_weaponRange.Invoke(definition, null)) return 0d;
                object entity = _amcGetEntityMethod.Invoke(target.TargetAmc, null);
                object modifiers = _shotModifiers.Invoke(null, new[] { eval.AttackerAmc, target.TargetAmc, null, null });
                object preview = _shotPreview.Invoke(null, new object[] {
                    eval.AttackerEfk, _gameApi.GetCharacterFromAspect(target.TargetAmc), target.Distance,
                    _targetLight.Invoke(entity, null), _nightVision.Invoke(eval.AttackerEfk, null),
                    _ammoType.Invoke(weapon, null), _isThreatened.Invoke(null, new[] { eval.AttackerAmc }),
                    1d, modifiers, null, null
                });
                double chance = (double)_hitChance.GetValue(preview);
                if (chance >= 0d && chance <= 1d) return chance;
            }
            catch (Exception ex)
            {
                if (!_reportedPreviewError)
                {
                    _reportedPreviewError = true;
                    _logger.Warn("Could not preview a ranged attack: " + ex.GetBaseException().Message);
                }
            }
            return null;
        }

        public bool TryRetreatFromVisibleEnemies(AiTargetEvaluation eval, int minimum)
        {
            UnderrailCompanionApi api = _gameApi.Companion;
            if (minimum <= 0 || CheckTargetExecuteMethod == null || api == null || !api.HasCombatRetreatApi) return false;
            object attacker = eval.AttackerEfk;
            object weapon = _getActiveWeapon.Invoke(_getCombatStats.Invoke(attacker, null), null);
            object definition = _getWeaponDefinition.Invoke(weapon, null);
            object subtype = _weaponSubtype.Invoke(definition, null);
            if (subtype != null && subtype.ToString().StartsWith("Pistol_", StringComparison.Ordinal)) return false;

            double range = (float)_weaponRange.Invoke(definition, null);
            double desired = Math.Min(minimum, range);
            double nearest = desired;
            var threats = new List<object>();
            foreach (AiTargetCandidate candidate in eval.Candidates)
            {
                if (!candidate.IsVisible) continue;
                nearest = Math.Min(nearest, candidate.Distance);
                threats.Add(_amcGetEntityMethod.Invoke(candidate.TargetAmc, null));
            }
            if (nearest >= desired || GetBoolProperty(eval.TacticProps, "attemptedToAdvanceOnRequest", false))
                return false;

            object combatant;
            if (!api.IsCharactersActiveCombatTurn(attacker, out combatant) || api.IsCharacterIncapacitated(attacker) ||
                api.IsCharacterFeared(attacker) || api.IsCharacterInVehicle(attacker) ||
                (bool)_immobilized.GetValue(_efkGetStatusMethod.Invoke(attacker, null))) return false;
            double movementPoints = (double)_movementPoints.GetValue(combatant);
            if (movementPoints < 10d) return false;
            object entity = GetEntityFromAi(eval.AiAspect);
            object accessor = _entityMoveAccessorFld.GetValue(entity);
            object movement = accessor == null ? null : _aleAccessorValFld.GetValue(accessor);
            object area = api.GetEntityArea(entity);
            object controlled = GetProperty(eval.AiProps, "ControlledTiles");
            if (movement == null || area == null || controlled == null || api.IsEntityExecutingAction(entity)) return false;

            object best = FindRetreatTile(entity, movement, area, controlled, threats, movementPoints, nearest, desired, range);
            if (best == null || !api.TryIssueCombatMove(movement, best)) return false;
            // Native tactics clear this flag at turn start and use it to avoid a second kite.
            if (eval.TacticProps != null)
                _setTacticProperty.Invoke(eval.TacticProps, new object[] { "kited", true });
            return true;
        }

        // Same reachable tiles and controlled-tile restriction as g8's single-enemy kite.
        // Center the search on the shooter so it can account for several nearby enemies.
        private object FindRetreatTile(object entity, object movement, object area, object controlled,
            List<object> threats, double movementPoints, double nearest, double desired, double range)
        {
            // Native movement costs 10 MP per tile. Bound the local search even on very fast creatures.
            int steps = (int)Math.Min(3d, movementPoints / 10d);
            object origin = _toPoint.Invoke(null, new[] { _entityCenter.Invoke(entity, null) });
            IEnumerable tiles = (IEnumerable)_nearbyTiles.Invoke(null,
                new object[] { movement, area, origin, origin, steps, steps, false });
            object areaId = _areaId.Invoke(area, null);
            int startX = (int)_pointX.GetValue(origin), startY = (int)_pointY.GetValue(origin);
            object best = null;
            double bestDistance = nearest, bestMove = double.MaxValue;
            foreach (object tile in tiles)
            {
                object point = _tilePoint.Invoke(tile, null);
                int x = (int)_pointX.GetValue(point), y = (int)_pointY.GetValue(point);
                int dx = Math.Abs(x - startX), dy = Math.Abs(y - startY);
                int move = 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy);
                if (move == 0 || move > movementPoints) continue;
                object vector = _vectorCtor.Invoke(new object[] { (float)x, (float)y });
                object location = _locationCtor.Invoke(new[] { areaId, vector });
                if (!(bool)_containsLocation.Invoke(controlled, new[] { location })) continue;
                double distance = double.MaxValue;
                foreach (object threat in threats)
                    distance = Math.Min(distance, (float)_pointDistance.Invoke(null, new[] { point, threat }));
                if (distance <= nearest || distance > range) continue;
                // Once safe, favor the cheapest move (including diagonals just beyond the minimum).
                distance = Math.Min(distance, desired);
                if (distance < bestDistance || (distance == bestDistance && move >= bestMove)) continue;
                bestDistance = distance;
                bestMove = move;
                best = tile;
            }
            return best;
        }
    }
}
