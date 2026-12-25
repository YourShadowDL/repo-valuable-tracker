using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RepoValuableTracker
{
    public enum DestroyKind
    {
        None = 0,
        Broken = 1,
        Extract = 2
    }

    /// <summary>
    /// Считает ценности текущего уровня. Всё считается локально по синхронизированному
    /// Photon-состоянию игры (ValuableObject.dollarValueCurrent, dollarHaulList, committedToExtraction,
    /// коробки ItemValuableBox), поэтому мод работает и в соло, и в коопе, и не шлёт собственных RPC.
    /// </summary>
    public partial class TrackerBehaviour : MonoBehaviour
    {
        public static TrackerBehaviour Instance;

        private sealed class Entry
        {
            public ValuableObject Obj;
            public string Name;
            public float Original;
            public float Current;
            public bool InZone;
            public bool Committed;

            public bool BrokenFlag;
            public bool ExtractFlag;
            public bool AbsorbedFlag;

            public bool HasPreBreak;
            public float PreBreakValue;

            public bool HasDestroyValue;
            public float DestroyValue;

            // Максимальная «просадка» цены этой вещи (original - current) за время жизни.
            public float Wear;
        }

        private sealed class BoxEntry
        {
            public ItemValuableBox Box;
            public float LastValue;
            public int Items;
            public bool InZone;
            public bool SoldFlag;
            public float SoldValue;
        }

        private readonly Dictionary<ValuableObject, Entry> _entries = new Dictionary<ValuableObject, Entry>();
        private readonly List<ValuableObject> _toRemove = new List<ValuableObject>();
        private readonly HashSet<GameObject> _haulSet = new HashSet<GameObject>();

        private readonly Dictionary<ItemValuableBox, BoxEntry> _boxes = new Dictionary<ItemValuableBox, BoxEntry>();
        private readonly List<ItemValuableBox> _boxToRemove = new List<ItemValuableBox>();
        private readonly HashSet<ItemValuableBox> _boxHaulSet = new HashSet<ItemValuableBox>();
        private float _boxScanTimer;

        private ValuableDirector _director;

        // История уровня (то, что уже извлечено / потеряно).
        private int _soldCount;
        private float _soldValue;
        private int _brokenCount;
        private float _brokenValue;

        // «Просела цена»: просадка цены у вещей, которые уже исчезли (суммируется при исчезновении).
        private float _wearFinalized;

        // Кэш для HUD (пересчитывается каждый кадр).
        private int _levelCount;
        private float _levelValue;
        private int _zoneCount;
        private float _zoneValue;
        private float _wearLoss;
        private bool _showHud;

        private bool _userHidden;

        private string _toggleKeyRaw;
        private UnityEngine.InputSystem.Key _toggleKey = UnityEngine.InputSystem.Key.F8;

        private void Awake()
        {
            Instance = this;
            _toggleKeyRaw = Plugin.CfgToggleKey.Value;
            ParseToggleKey();
            if (!ValuableFields.Ok)
            {
                Plugin.Log.LogError("[RVT] Не удалось найти поля ValuableObject через reflection — цены читаться не будут.");
            }
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        private void OnDestroy()
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            if (Instance == this) Instance = null;
        }

        private void OnActiveSceneChanged(Scene oldScene, Scene newScene)
        {
            _director = null;
            ResetState("смена сцены");
        }

        private void ResetState(string reason)
        {
            _entries.Clear();
            _haulSet.Clear();
            _boxes.Clear();
            _boxHaulSet.Clear();
            _boxScanTimer = 0f;

            _soldCount = 0;
            _soldValue = 0f;
            _brokenCount = 0;
            _brokenValue = 0f;
            _wearFinalized = 0f;

            _levelCount = 0;
            _levelValue = 0f;
            _zoneCount = 0;
            _zoneValue = 0f;
            _wearLoss = 0f;
            _showHud = false;
            Dbg($"RESET ({reason})");
        }

        private static bool IsRunLevel()
        {
            try
            {
                return SemiFunc.RunIsLevel();
            }
            catch
            {
                return false;
            }
        }

        private void ParseToggleKey()
        {
            _toggleKey = UnityEngine.InputSystem.Key.None;
            if (!string.IsNullOrEmpty(_toggleKeyRaw) &&
                System.Enum.TryParse(_toggleKeyRaw, true, out UnityEngine.InputSystem.Key parsed))
            {
                _toggleKey = parsed;
            }
        }

        private void Update()
        {
            if (!Plugin.CfgEnabled.Value)
            {
                _showHud = false;
                return;
            }

            // Горячая клавиша показа/скрытия (работает и на уровнях, и в меню).
            if (_toggleKeyRaw != Plugin.CfgToggleKey.Value)
            {
                _toggleKeyRaw = Plugin.CfgToggleKey.Value;
                ParseToggleKey();
                if (_toggleKey == UnityEngine.InputSystem.Key.None)
                {
                    Plugin.Log.LogWarning($"[RVT] Не удалось распознать клавишу переключения HUD: '{_toggleKeyRaw}'");
                }
            }
            if (_toggleKey != UnityEngine.InputSystem.Key.None)
            {
                try
                {
                    var kb = UnityEngine.InputSystem.Keyboard.current;
                    if (kb != null && kb[_toggleKey].wasPressedThisFrame)
                    {
                        _userHidden = !_userHidden;
                    }
                }
                catch { /* ignore */ }
            }

            if (!IsRunLevel())
            {
                if (_director != null)
                {
                    _director = null;
                    ResetState("не уровень");
                }
                _showHud = false;
                return;
            }

            var director = ValuableDirector.instance;
            if (director == null || director.valuableList == null)
            {
                // Сцена выгружается или уровень ещё не построен: тихо сбрасываем состояние,
                // чтобы массовое уничтожение объектов не записалось в «сломано».
                if (_director != null)
                {
                    _director = null;
                    ResetState("ValuableDirector исчез");
                }
                _showHud = false;
                return;
            }

            if (!ReferenceEquals(director, _director))
            {
                _director = director;
                ResetState("новый ValuableDirector");
            }

            Poll(director);
            _showHud = !_userHidden && (_entries.Count > 0 || _boxes.Count > 0 || _soldCount > 0 || _brokenCount > 0);
        }

        private void Poll(ValuableDirector director)
        {
            // Вещи, лежащие в зоне квоты (извлечения) — игра синхронизирует список на всех клиентах.
            _haulSet.Clear();
            var rd = RoundDirector.instance;
            if (rd != null && rd.dollarHaulList != null)
            {
                var haul = rd.dollarHaulList;
                for (int i = 0; i < haul.Count; i++)
                {
                    var go = haul[i];
                    if (go != null) _haulSet.Add(go);
                }
            }

            // 1. Регистрация новых вещей уровня.
            var list = director.valuableList;
            for (int i = 0; i < list.Count; i++)
            {
                var v = list[i];
                if (v == null || _entries.ContainsKey(v)) continue;

                var e = new Entry
                {
                    Obj = v,
                    Name = v.gameObject != null ? v.gameObject.name : "Valuable",
                    Original = ValuableFields.GetOriginal(v),
                    Current = ValuableFields.GetCurrent(v),
                    Committed = ValuableFields.GetCommitted(v)
                };
                e.InZone = e.Committed || (v.gameObject != null && _haulSet.Contains(v.gameObject));
                e.Wear = Mathf.Max(0f, e.Original - e.Current);
                _entries[v] = e;
                Dbg($"ADD {e.Name}: цена {e.Current:F0} (исходная {e.Original:F0})");
            }

            // 2. Опрос существующих.
            _toRemove.Clear();
            foreach (var kv in _entries)
            {
                var e = kv.Value;
                var v = e.Obj;
                if (v == null)
                {
                    HandleVanished(e);
                    _toRemove.Add(kv.Key);
                    continue;
                }

                float cur = ValuableFields.GetCurrent(v);
                float orig = ValuableFields.GetOriginal(v);
                bool comm = ValuableFields.GetCommitted(v);
                bool inList = v.gameObject != null && _haulSet.Contains(v.gameObject);
                bool inZone = comm || inList;

                if (Mathf.Abs(cur - e.Current) >= 0.5f)
                {
                    Dbg($"VALUE {e.Name}: {e.Current:F0} -> {cur:F0} (исходная {orig:F0}, потеря {orig - cur:F0})");
                }
                if (inZone != e.InZone)
                {
                    Dbg($"ZONE {e.Name}: {(inZone ? "В ЗОНЕ КВОТЫ" : "ВНЕ ЗОНЫ")} (committed={comm}, inList={inList})");
                }

                e.Original = orig;
                e.Current = cur;
                e.Committed = comm;
                e.InZone = inZone;
                float w = Mathf.Max(0f, orig - cur);
                if (w > e.Wear) e.Wear = w;
            }
            for (int i = 0; i < _toRemove.Count; i++) _entries.Remove(_toRemove[i]);

            // 3. Коробки-накопители.
            PollBoxes();

            // 4. Пересчёт итогов для HUD.
            int lc = 0, zc = 0;
            float lv = 0f, zv = 0f, wear = 0f;
            foreach (var kv in _entries)
            {
                var e = kv.Value;
                if (e.AbsorbedFlag) continue; // уже внутри коробки — учтено в её стоимости
                if (e.InZone)
                {
                    zc++;
                    zv += e.Current;
                }
                else
                {
                    lc++;
                    lv += e.Current;
                }
                wear += e.Wear;
            }
            foreach (var kv in _boxes)
            {
                var be = kv.Value;
                if (be.LastValue <= 0.5f) continue;
                int cnt = be.Items > 0 ? be.Items : 1;
                if (be.InZone)
                {
                    zc += cnt;
                    zv += be.LastValue;
                }
                else
                {
                    lc += cnt;
                    lv += be.LastValue;
                }
            }
            _levelCount = lc;
            _levelValue = lv;
            _zoneCount = zc;
            _zoneValue = zv;
            _wearLoss = wear + _wearFinalized;
        }

        private void PollBoxes()
        {
            // Периодический поиск коробок в сцене (на случай коробок с сохранённым содержимым).
            _boxScanTimer -= Time.deltaTime;
            if (_boxScanTimer <= 0f)
            {
                _boxScanTimer = 1f;
                try
                {
                    var found = FindObjectsOfType<ItemValuableBox>();
                    for (int i = 0; i < found.Length; i++) RegisterBox(found[i]);
                }
                catch { /* ignore */ }
            }

            // Коробки в зоне извлечения.
            _boxHaulSet.Clear();
            var rd = RoundDirector.instance;
            if (rd != null && rd.valuableBoxHaulList != null)
            {
                var list = rd.valuableBoxHaulList;
                for (int i = 0; i < list.Count; i++)
                {
                    var b = list[i];
                    if (b == null) continue;
                    _boxHaulSet.Add(b);
                    RegisterBox(b);
                }
            }

            _boxToRemove.Clear();
            foreach (var kv in _boxes)
            {
                var e = kv.Value;
                var b = e.Box;

                if (b == null)
                {
                    // Объект уничтожен Photon/Unity (извлечение, изъятие и т.п.).
                    FinishBox(e, destroyed: true);
                    _boxToRemove.Add(kv.Key);
                    continue;
                }
                if (!b.gameObject.activeInHierarchy)
                {
                    // Коробка «взорвалась» (ExplodeValuableBox): SetActive(false), ценность обнулена.
                    FinishBox(e, destroyed: false);
                    _boxToRemove.Add(kv.Key);
                    continue;
                }

                float cur = b.CurrentValue;
                if (cur > e.LastValue + 0.5f)
                {
                    Dbg($"BOX +{cur - e.LastValue:F0} (итого {cur:F0})");
                    e.LastValue = cur;
                }
                bool zone = _boxHaulSet.Contains(b) || b.InExtractionPoint;
                if (zone != e.InZone) Dbg($"BOX ZONE: {(zone ? "В ЗОНЕ КВОТЫ" : "ВНЕ ЗОНЫ")}");
                e.InZone = zone;
            }
            for (int i = 0; i < _boxToRemove.Count; i++) _boxes.Remove(_boxToRemove[i]);
        }

        private void FinishBox(BoxEntry e, bool destroyed)
        {
            // Если хост пометил извлечение (SoldFlag) — это продажа.
            // Если объект исчез, будучи в зоне извлечения (клиент без RPC-флага) — тоже продажа.
            bool wasSold = e.SoldFlag || (destroyed && e.InZone);
            float val = (e.SoldFlag && e.SoldValue > 0.5f) ? e.SoldValue : e.LastValue;
            int cnt = e.Items > 0 ? e.Items : 1;
            if (val <= 0.5f && e.Items <= 0) return; // пустая коробка исчезла — не считаем

            if (wasSold)
            {
                _soldCount += cnt;
                _soldValue += val;
                Dbg($"SOLD BOX: {cnt} шт. +{val:F0}");
            }
            else
            {
                _brokenCount += cnt;
                _brokenValue += val;
                Dbg($"LOST BOX: {cnt} шт. -{val:F0}");
            }
        }

        private void HandleVanished(Entry e)
        {
            if (e.AbsorbedFlag)
            {
                // Ценность внутри коробки: деньги учтены в её CurrentValue. Просела только уценка до поглощения.
                _wearFinalized += e.Wear;
                Dbg($"ABSORBED {e.Name}: {e.Current:F0} -> в коробке");
                return;
            }

            bool sold = !e.BrokenFlag && (e.Committed || e.InZone);
            if (sold)
            {
                // При продаже в «просела цена» идёт только уценка от повреждений;
                // остаток цены уходит в «Сдано».
                _wearFinalized += e.Wear;
                float value = e.HasDestroyValue ? e.DestroyValue : e.Current;
                _soldCount++;
                _soldValue += value;
                Dbg($"SOLD {e.Name}: +{value:F0} (committed={e.Committed}, inZone={e.InZone}, просадка за жизнь={e.Wear:F0})");
            }
            else
            {
                // При разрушении/потере вещь стоит целиком свою исходную цену,
                // а не остаток на момент поломки.
                float residual = e.HasDestroyValue ? e.DestroyValue : e.Current;
                float fullPrice = e.Original > 0.5f ? e.Original : Mathf.Max(e.Current, residual);
                _brokenCount++;
                _brokenValue += fullPrice;

                // В «просела цена» входит и уценка за жизнь, и остаток цены,
                // сгорающий в момент разрушения (итого — полная исходная цена вещи).
                _wearFinalized += fullPrice;
                Dbg($"BROKEN {e.Name}: -{fullPrice:F0} (исходная {e.Original:F0}, остаток при разрушении {residual:F0}, уценка за жизнь {e.Wear:F0}; flagBroken={e.BrokenFlag}, flagExtract={e.ExtractFlag}, committed={e.Committed}, inZone={e.InZone})");
            }
        }

        // ------------------------------------------------------------ вызовы из Harmony-патчей

        public void NotifyDestroy(ValuableObject va, DestroyKind kind)
        {
            if (va == null || !_entries.TryGetValue(va, out var e)) return;
            if (e.AbsorbedFlag) return; // поглощённая ценность не продаётся и не ломается

            if (kind == DestroyKind.Broken)
            {
                if (!e.BrokenFlag)
                {
                    e.BrokenFlag = true;
                    float cur = ValuableFields.GetCurrent(va);
                    if (!e.HasDestroyValue)
                    {
                        e.HasDestroyValue = true;
                        e.DestroyValue = cur;
                    }
                    Dbg($"FLAG broken {e.Name} (цена при поломке {cur:F0})");
                }
            }
            else if (kind == DestroyKind.Extract && !e.BrokenFlag)
            {
                if (!e.ExtractFlag)
                {
                    e.ExtractFlag = true;
                    e.HasDestroyValue = true;
                    e.DestroyValue = ValuableFields.GetCurrent(va);
                    Dbg($"FLAG extract {e.Name} (цена {e.DestroyValue:F0})");
                }
            }
        }

        public void NotifyPreBreak(ValuableObject va)
        {
            if (va == null || !_entries.TryGetValue(va, out var e)) return;
            float cur = ValuableFields.GetCurrent(va);
            e.HasPreBreak = true;
            e.PreBreakValue = cur;
            Dbg($"PRE-BREAK {e.Name}: цена до урона {cur:F0}");
        }

        public void NotifyAbsorb(ItemValuableBox box, ValuableObject va)
        {
            if (box == null) return;
            RegisterBox(box);
            if (_boxes.TryGetValue(box, out var be)) be.Items++;
            if (va != null && _entries.TryGetValue(va, out var e))
            {
                e.AbsorbedFlag = true;
                Dbg($"ABSORB {e.Name} -> коробка (цена сейчас {ValuableFields.GetCurrent(va):F0})");
            }
        }

        public void NotifyBoxDestroy(ItemValuableBox box)
        {
            if (box == null) return;
            RegisterBox(box);
            if (!_boxes.TryGetValue(box, out var be)) return;

            float val = box.ExtractionValue > 0.5f
                ? box.ExtractionValue
                : (box.CurrentValue > 0.5f ? box.CurrentValue : be.LastValue);
            if (val > be.LastValue) be.LastValue = val;
            be.SoldFlag = true;
            be.SoldValue = val;
            Dbg($"FLAG box-extract: {val:F0}");
        }

        private void RegisterBox(ItemValuableBox box)
        {
            if (box == null || _boxes.ContainsKey(box)) return;
            var be = new BoxEntry
            {
                Box = box,
                LastValue = box.CurrentValue
            };
            _boxes[box] = be;
            if (be.LastValue > 0.5f) Dbg($"BOX+ {box.gameObject.name}: ценность {be.LastValue:F0}");
        }

        private void Dbg(string message)
        {
            if (Plugin.CfgDebugLog.Value)
            {
                Plugin.Log.LogInfo("[RVT] " + message);
            }
        }
    }
}
