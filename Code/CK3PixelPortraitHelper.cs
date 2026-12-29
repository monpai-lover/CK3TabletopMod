using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Renders authentic WorldBox pixel-art characters (Kings, Leaders, Warriors with royal capes, crowns,
    /// skin tones, hair/beards and live idle animation) inside an antique-gold CK3 portrait frame.
    /// Supports both live WorldBox Actors (F5 Lord Mode) and synthetic historical rulers in Pure CK3 Native Mode (F4)!
    /// </summary>
    public static class CK3PixelPortraitHelper
    {
        private sealed class PortraitAnimCache
        {
            public Sprite[] Frames;
        }

        private sealed class GrayPortraitEntry
        {
            public Texture2D Tex;
            public Sprite Sprite;
            public long LastUsedTick;
        }

        private const int MaxGrayPortraitCache = 256;

        private static readonly Dictionary<long, PortraitAnimCache> NativeCache = new Dictionary<long, PortraitAnimCache>(128);
        private static readonly Dictionary<long, PortraitAnimCache> ActorCache = new Dictionary<long, PortraitAnimCache>(64);
        private static readonly Dictionary<long, GrayPortraitEntry> DeadGrayscaleCache = new Dictionary<long, GrayPortraitEntry>(128);
        private static long _grayCacheClock;

        private static Texture2D _frameBgTex;
        private static Texture2D _frameInnerTex;
        private static Texture2D _goldBorderTex;
        private static Texture2D _vignetteTex;
        private static bool _texturesBuilt;

        public static void ClearCache()
        {
            NativeCache.Clear();
            ActorCache.Clear();
            foreach (KeyValuePair<long, GrayPortraitEntry> kv in DeadGrayscaleCache)
            {
                GrayPortraitEntry e = kv.Value;
                if (e == null) continue;
                if (e.Sprite != null) UnityEngine.Object.Destroy(e.Sprite);
                if (e.Tex != null) UnityEngine.Object.Destroy(e.Tex);
            }
            DeadGrayscaleCache.Clear();
            _grayCacheClock = 0L;
        }

        // =====================================================================
        // Wiki Dynasty Portrait API (Live = Color Sprite, Dead = Grayscale Sprite)
        // =====================================================================

        /// <summary>
        /// Returns an authentic WorldBox pixel character Sprite for Wiki portrait frames:
        /// - Live Actor: crisp full-color WorldBox sprite (via GetOrBuildActorFrames / DynamicActorSpriteCreatorUI).
        /// - Dead / Reloaded Actor: reconstructed 1:1 from DynastyMemberRecord visual fingerprint &amp; converted to
        ///   high-contrast grayscale via GPU-safe RenderTexture blit (256-slot LRU cached).
        /// </summary>
        public static Sprite GetActorPortraitSprite(Actor liveActor, DynastyMemberRecord rec, out bool isDead)
        {
            isDead = false;

            // 1. Live actor directly provided
            if (liveActor != null && liveActor.isAlive() && !liveActor.isRekt())
            {
                Sprite liveSp = ExtractFirstFrame(GetOrBuildActorFrames(liveActor, liveActor.kingdom));
                if (liveSp != null) return liveSp;
            }

            // 2. Try locating live actor via rec.ActorId if record says alive
            if (rec != null && !rec.IsDead && rec.ActorId > 0L)
            {
                Actor found = CK3DynastySystem.TryFindLiveActor(rec.ActorId);
                if (found != null && found.isAlive() && !found.isRekt())
                {
                    Sprite liveSp = ExtractFirstFrame(GetOrBuildActorFrames(found, found.kingdom));
                    if (liveSp != null) return liveSp;
                }
            }

            // 3. Dead / missing actor -> reconstruct from DynastyMemberRecord & render grayscale
            if (rec != null)
            {
                isDead = true;
                return GetOrBuildDeadGrayscaleSprite(rec);
            }

            isDead = true;
            return null;
        }

        public static Sprite GetActorPortraitByActorId(long actorId, out bool isDead)
        {
            Actor live = CK3DynastySystem.TryFindLiveActor(actorId);
            DynastyMemberRecord rec = CK3DynastySystem.GetMemberRecord(actorId);
            return GetActorPortraitSprite(live, rec, out isDead);
        }

        public static Sprite GetHouseLeadPortraitSprite(DynastyHouseRecord house, out bool isDead)
        {
            isDead = true;
            if (house == null) return null;

            // Priority 1: Live Head of House
            if (house.HeadActorId > 0L)
            {
                Actor liveHead = CK3DynastySystem.TryFindLiveActor(house.HeadActorId);
                if (liveHead != null)
                {
                    return GetActorPortraitSprite(liveHead, CK3DynastySystem.GetMemberRecord(house.HeadActorId), out isDead);
                }
            }

            // Priority 2: Any living King or living member in house
            DynastyMemberRecord bestDead = null;
            int bestDeadScore = -1;
            if (house.Members != null)
            {
                for (int i = 0; i < house.Members.Count; i++)
                {
                    DynastyMemberRecord m = house.Members[i];
                    if (m == null) continue;
                    if (!m.IsDead)
                    {
                        Actor live = CK3DynastySystem.TryFindLiveActor(m.ActorId);
                        if (live != null)
                        {
                            if ((m.RoleFlags & CK3DynastySystem.RoleKing) != 0)
                                return GetActorPortraitSprite(live, m, out isDead);
                        }
                    }
                    int sc = ((m.RoleFlags & CK3DynastySystem.RoleKing) != 0 ? 1000 : 0)
                           + ((m.RoleFlags & CK3DynastySystem.RoleFounder) != 0 ? 800 : 0)
                           + (m.ActorId == house.HeadActorId ? 600 : 0)
                           + ((m.RoleFlags & CK3DynastySystem.RoleChief) != 0 ? 400 : 0)
                           + Math.Min(200, m.Kills);
                    if (sc > bestDeadScore) { bestDeadScore = sc; bestDead = m; }
                }

                // Second pass for any living non-king member
                for (int i = 0; i < house.Members.Count; i++)
                {
                    DynastyMemberRecord m = house.Members[i];
                    if (m == null || m.IsDead) continue;
                    Actor live = CK3DynastySystem.TryFindLiveActor(m.ActorId);
                    if (live != null)
                    {
                        return GetActorPortraitSprite(live, m, out isDead);
                    }
                }
            }

            // Priority 3: Founder or most illustrious deceased ancestor (grayscale)
            if (house.FounderActorId > 0L)
            {
                DynastyMemberRecord fRec = CK3DynastySystem.GetMemberRecord(house.FounderActorId);
                if (fRec != null) return GetActorPortraitSprite(null, fRec, out isDead);
            }
            if (bestDead != null)
            {
                return GetActorPortraitSprite(null, bestDead, out isDead);
            }
            return null;
        }

        private static Sprite ExtractFirstFrame(Sprite[] frames)
        {
            if (frames == null) return null;
            for (int i = 0; i < frames.Length; i++)
            {
                if (frames[i] != null) return frames[i];
            }
            return null;
        }

        private static Sprite GetOrBuildDeadGrayscaleSprite(DynastyMemberRecord rec)
        {
            if (rec == null) return null;
            long key = ComputeRecordCacheKey(rec);
            GrayPortraitEntry cached;
            if (DeadGrayscaleCache.TryGetValue(key, out cached) && cached != null && cached.Sprite != null && cached.Tex != null)
            {
                cached.LastUsedTick = ++_grayCacheClock;
                return cached.Sprite;
            }

            Sprite colorSp = BuildSyntheticRecordSprite(rec);
            if (colorSp == null) return null;

            Texture2D grayTex;
            Sprite graySp = ConvertSpriteToGrayscale(colorSp, out grayTex);
            if (graySp == null || grayTex == null) return colorSp;

            if (DeadGrayscaleCache.Count >= MaxGrayPortraitCache)
            {
                EvictOldestGrayPortrait();
            }
            DeadGrayscaleCache[key] = new GrayPortraitEntry
            {
                Tex = grayTex,
                Sprite = graySp,
                LastUsedTick = ++_grayCacheClock
            };
            return graySp;
        }

        private static long ComputeRecordCacheKey(DynastyMemberRecord rec)
        {
            unchecked
            {
                int colHash = string.IsNullOrEmpty(rec.ColorHex) ? 0 : rec.ColorHex.GetHashCode();
                int assetHash = string.IsNullOrEmpty(rec.AssetId) ? 0 : rec.AssetId.GetHashCode();
                long k = rec.ActorId * 1099511628211L;
                k ^= ((long)rec.RoleFlags << 48);
                k ^= ((long)(rec.HeadId & 0xFF) << 40);
                k ^= ((long)(rec.PhenotypeIdx & 0xFF) << 32);
                k ^= ((long)(rec.PhenotypeShade & 0xF) << 28);
                k ^= (rec.IsFemale ? (1L << 27) : 0L);
                k ^= (long)(colHash ^ assetHash);
                return k;
            }
        }

        private static void EvictOldestGrayPortrait()
        {
            bool found = false;
            long victimKey = 0L;
            long oldestTick = long.MaxValue;
            foreach (KeyValuePair<long, GrayPortraitEntry> kv in DeadGrayscaleCache)
            {
                long t = kv.Value != null ? kv.Value.LastUsedTick : 0L;
                if (!found || t < oldestTick)
                {
                    found = true;
                    victimKey = kv.Key;
                    oldestTick = t;
                }
            }
            if (found)
            {
                GrayPortraitEntry e;
                if (DeadGrayscaleCache.TryGetValue(victimKey, out e))
                {
                    DeadGrayscaleCache.Remove(victimKey);
                    if (e != null)
                    {
                        if (e.Sprite != null) UnityEngine.Object.Destroy(e.Sprite);
                        if (e.Tex != null) UnityEngine.Object.Destroy(e.Tex);
                    }
                }
            }
        }

        internal static Sprite BuildSyntheticRecordSprite(DynastyMemberRecord rec)
        {
            try
            {
                if (AssetManager.actor_library == null) return null;
                ActorAsset asset = !string.IsNullOrEmpty(rec.AssetId) ? AssetManager.actor_library.get(rec.AssetId) : null;
                if (asset == null) asset = AssetManager.actor_library.get("human");
                if (asset == null || asset.texture_asset == null) return null;

                ActorTextureSubAsset texAsset = asset.texture_asset;
                bool isKing = (rec.RoleFlags & CK3DynastySystem.RoleKing) != 0;
                bool isLeader = (rec.RoleFlags & CK3DynastySystem.RoleLeader) != 0;
                bool isWarrior = (rec.RoleFlags & CK3DynastySystem.RoleWarrior) != 0;
                bool isWise = (rec.RoleFlags & CK3DynastySystem.RoleWise) != 0;

                // Only override path for King/Leader/Warrior; for ordinary citizens pass null so WorldBox's
                // canonical texAsset.getUnitTexturePathForUI(asset) selects a valid container with head slots!
                string chosenPath = null;
                if (isKing && !string.IsNullOrEmpty(texAsset.texture_path_king))
                    chosenPath = texAsset.texture_path_king;
                else if (isLeader && !string.IsNullOrEmpty(texAsset.texture_path_leader))
                    chosenPath = texAsset.texture_path_leader;
                else if (isWarrior && !string.IsNullOrEmpty(texAsset.texture_path_warrior))
                    chosenPath = texAsset.texture_path_warrior;

                AnimationContainerUnit container = DynamicActorSpriteCreatorUI.getContainerForUI(
                    asset, true, texAsset, null, false, null, chosenPath);
                if (container == null && !string.IsNullOrEmpty(chosenPath))
                    container = DynamicActorSpriteCreatorUI.getContainerForUI(asset, true, texAsset);
                if (container == null) return null;

                Sprite[] baseFrames = ExtractBaseFrames(container);
                Sprite frame0 = ExtractFirstFrame(baseFrames);
                if (frame0 == null) return null;

                Color parsedCol = new Color(0.78f, 0.69f, 0.50f, 1f);
                if (!string.IsNullOrEmpty(rec.ColorHex))
                {
                    Color c;
                    if (ColorUtility.TryParseHtmlString("#" + rec.ColorHex.TrimStart('#'), out c))
                        parsedCol = c;
                }
                ColorAsset colorAsset = FindClosestColorAsset((Color32)parsedCol);
                ActorSex sex = rec.IsFemale ? ActorSex.Female : ActorSex.Male;
                long aid = rec.ActorId > 0L ? rec.ActorId : 1L;

                // CRITICAL: DynamicActorSpriteCreatorUI.getSpriteHeadForUI indexes heads_male[pHeadId] directly
                // when pHeadId != -1 (no bounds check!). Always clamp to valid array length or pass -1!
                int headId = -1;
                if (rec.HeadId >= 0)
                {
                    Sprite[] headArr = (sex == ActorSex.Female) ? container.heads_female : container.heads_male;
                    if (headArr != null && headArr.Length > 0)
                        headId = rec.HeadId % headArr.Length;
                }

                int phenIdx = rec.PhenotypeIdx >= 0 ? rec.PhenotypeIdx : 0;
                int phenShade = Mathf.Clamp(rec.PhenotypeShade, 0, 3);

                Sprite sp = DynamicActorSpriteCreatorUI.getUnitSpriteForUI(
                    asset, frame0, container,
                    true, sex, phenIdx, phenShade,
                    colorAsset, aid, headId,
                    false, isKing, isWarrior, isWise);

                // CRITICAL: DynamicSpritesLibrary.units uses a big atlas whose CPU pixels[] are NOT uploaded to
                // atlas.texture until checkDirty() runs at end-of-frame! Flush immediately so grayscale readback
                // reads real unit pixels instead of all-zero transparent atlas memory!
                if (sp != null && AssetManager.dynamic_sprites_library != null)
                {
                    AssetManager.dynamic_sprites_library.checkDirty();
                }
                return sp;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Synthetic dead portrait build fallback: " + ex.Message);
                return null;
            }
        }

        private static Sprite ConvertSpriteToGrayscale(Sprite srcSprite, out Texture2D grayTex)
        {
            grayTex = null;
            if (srcSprite == null || srcSprite.texture == null) return null;

            // Ensure any freshly constructed DynamicSpritesLibrary atlas pixels are uploaded before readback
            if (AssetManager.dynamic_sprites_library != null)
            {
                AssetManager.dynamic_sprites_library.checkDirty();
            }

            RenderTexture rt = null;
            RenderTexture prev = RenderTexture.active;
            try
            {
                Texture2D srcTex = srcSprite.texture;
                Rect tr = srcSprite.textureRect;
                if (tr.width <= 0.5f || tr.height <= 0.5f) tr = srcSprite.rect;
                int rx = Mathf.Clamp(Mathf.RoundToInt(tr.x), 0, Math.Max(0, srcTex.width - 1));
                int ry = Mathf.Clamp(Mathf.RoundToInt(tr.y), 0, Math.Max(0, srcTex.height - 1));
                int pw = Mathf.Clamp(Mathf.RoundToInt(tr.width), 1, Math.Max(1, srcTex.width - rx));
                int ph = Mathf.Clamp(Mathf.RoundToInt(tr.height), 1, Math.Max(1, srcTex.height - ry));

                Color32[] cols;
                if (srcTex.isReadable)
                {
                    // Exact CPU readback directly from WorldBox dynamic atlas (zero RT blit/Y-flip artifacts!)
                    Color[] srcF = srcTex.GetPixels(rx, ry, pw, ph);
                    cols = new Color32[srcF.Length];
                    for (int i = 0; i < srcF.Length; i++)
                    {
                        cols[i] = (Color32)srcF[i];
                    }
                }
                else
                {
                    float tw = Mathf.Max(1f, srcTex.width);
                    float th = Mathf.Max(1f, srcTex.height);
                    Vector2 uvScale = new Vector2((float)pw / tw, (float)ph / th);
                    Vector2 uvOffset = new Vector2((float)rx / tw, (float)ry / th);

                    rt = RenderTexture.GetTemporary(pw, ph, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                    rt.filterMode = FilterMode.Point;
                    RenderTexture.active = rt;
                    GL.Clear(true, true, Color.clear);
                    Graphics.Blit(srcTex, rt, uvScale, uvOffset);

                    Texture2D tmpRead = new Texture2D(pw, ph, TextureFormat.RGBA32, false);
                    tmpRead.ReadPixels(new Rect(0f, 0f, pw, ph), 0, 0, false);
                    cols = tmpRead.GetPixels32();
                    UnityEngine.Object.Destroy(tmpRead);
                }

                int opaquePixels = 0;
                for (int i = 0; i < cols.Length; i++)
                {
                    Color32 c = cols[i];
                    if (c.a == 0) continue;
                    if (c.a > 12) opaquePixels++;
                    // Rec.601 luminance with gentle contrast lift so dark pixel outlines stay razor-sharp
                    float lum = (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) / 255f;
                    lum = Mathf.Clamp01((lum - 0.5f) * 1.18f + 0.52f);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(lum * 255f), 0, 255);
                    cols[i] = new Color32(g, g, g, c.a);
                }

                // Never cache or return an empty/all-transparent sprite!
                if (opaquePixels == 0)
                {
                    return null;
                }

                Texture2D dst = new Texture2D(pw, ph, TextureFormat.RGBA32, false);
                dst.hideFlags = HideFlags.HideAndDontSave;
                dst.filterMode = FilterMode.Point;
                dst.wrapMode = TextureWrapMode.Clamp;
                dst.SetPixels32(cols);
                dst.Apply(false, false);

                grayTex = dst;
                Sprite sp = Sprite.Create(dst, new Rect(0f, 0f, pw, ph), new Vector2(0.5f, 0.5f), 1f);
                sp.hideFlags = HideFlags.HideAndDontSave;
                return sp;
            }
            catch (Exception ex)
            {
                if (grayTex != null) { UnityEngine.Object.Destroy(grayTex); grayTex = null; }
                Debug.LogWarning("[CK3TabletopMod] Grayscale portrait conversion fallback: " + ex.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>
        /// Draws a CK3 framed animated WorldBox pixel ruler portrait for a CK3 Native 13,269-province realm.
        /// </summary>
        public static void DrawNativeRealmPortrait(Rect rect, NativeRealm realm)
        {
            if (realm == null) return;
            EnsureFrameTextures();

            Color realmCol = new Color(realm.Color.r / 255f, realm.Color.g / 255f, realm.Color.b / 255f, 1f);
            Sprite[] frames = GetOrBuildNativeFrames(realm);
            DrawFramedPixelSprite(rect, frames, realmCol, realm.Tier, realm.Gov, realm.Id);
        }

        /// <summary>
        /// Draws a CK3 framed animated WorldBox pixel portrait for a live WorldBox Actor (F5 Lord Mode).
        /// </summary>
        public static void DrawLiveActorPortrait(Rect rect, Actor actor, Kingdom kingdom, int tier, int gov)
        {
            EnsureFrameTextures();

            Color realmCol = new Color(0.55f, 0.36f, 0.18f, 1f);
            if (kingdom != null && !kingdom.isRekt() && kingdom.getColor() != null)
            {
                realmCol = kingdom.getColor().getColorMain();
            }

            Sprite[] frames = GetOrBuildActorFrames(actor, kingdom);
            long seed = actor != null ? actor.id : (kingdom != null ? kingdom.id : 1L);
            DrawFramedPixelSprite(rect, frames, realmCol, tier, gov, seed);
        }

        private static void DrawFramedPixelSprite(Rect rect, Sprite[] frames, Color realmCol, int tier, int gov, long animSeed)
        {
            Color prev = GUI.color;

            // 1. Outer antique-gold metallic rim
            GUI.color = Color.white;
            GUI.DrawTexture(rect, _goldBorderTex);

            Rect inner = new Rect(rect.x + 2f, rect.y + 2f, Mathf.Max(4f, rect.width - 4f), Mathf.Max(4f, rect.height - 4f));

            // 2. Dark velvet portrait background gently tinted by realm heraldry color
            GUI.color = new Color(
                Mathf.Lerp(0.11f, realmCol.r * 0.42f, 0.55f),
                Mathf.Lerp(0.09f, realmCol.g * 0.42f, 0.55f),
                Mathf.Lerp(0.07f, realmCol.b * 0.42f, 0.55f),
                0.98f);
            GUI.DrawTexture(inner, _frameBgTex);

            // Soft vignette / spotlight behind pixel monarch
            GUI.color = new Color(
                Mathf.Lerp(0.32f, realmCol.r, 0.45f),
                Mathf.Lerp(0.26f, realmCol.g, 0.45f),
                Mathf.Lerp(0.18f, realmCol.b, 0.45f),
                0.55f);
            GUI.DrawTexture(inner, _vignetteTex);

            // 3. Crisp WorldBox pixel sprite (point-filtered, aspect-preserved, gentle idle animation)
            if (frames != null && frames.Length > 0)
            {
                int idx = Mathf.Abs((int)(Time.unscaledTime * 4.2f + (animSeed & 31L) * 0.37f)) % frames.Length;
                Sprite spr = frames[idx];
                if (spr != null && spr.texture != null)
                {
                    Rect tr = spr.textureRect;
                    float tw = spr.texture.width;
                    float th = spr.texture.height;
                    if (tw > 0f && th > 0f && tr.width > 0f && tr.height > 0f)
                    {
                        Rect uv = new Rect(tr.x / tw, tr.y / th, tr.width / tw, tr.height / th);

                        // Scale pixel character cleanly inside frame with generous breathing room for crown + cape
                        float availW = inner.width * 0.86f;
                        float availH = inner.height * 0.86f;
                        float scale = Mathf.Min(availW / tr.width, availH / tr.height);
                        // Snap to integer pixel multiplier when possible for razor-sharp pixel art
                        if (scale >= 2.0f) scale = Mathf.Floor(scale * 2f) * 0.5f;

                        float drawW = tr.width * scale;
                        float drawH = tr.height * scale;
                        float drawX = inner.x + (inner.width - drawW) * 0.5f;
                        // Slightly anchor toward bottom-center like a royal bust/standing portrait
                        float drawY = inner.y + (inner.height - drawH) * 0.58f;

                        // Subtle drop shadow directly under sprite
                        GUI.color = new Color(0f, 0f, 0f, 0.42f);
                        GUI.DrawTextureWithTexCoords(new Rect(drawX + 1.5f, drawY + 2f, drawW, drawH), spr.texture, uv, true);

                        GUI.color = Color.white;
                        GUI.DrawTextureWithTexCoords(new Rect(drawX, drawY, drawW, drawH), spr.texture, uv, true);
                    }
                }
            }

            // 4. Inner subtle gold pinstripe
            GUI.color = new Color(0.84f, 0.68f, 0.36f, 0.45f);
            GUI.DrawTexture(inner, _frameInnerTex);

            // 5. Corner badges: CK3 Tier Crown (top-left) + Government emblem (bottom-right)
            float badgeSz = Mathf.Clamp(rect.width * 0.30f, 15f, 22f);
            Texture2D crown = TabletopAssets.CrownIcon(tier);
            if (crown != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(rect.x - 2f, rect.y - 2f, badgeSz, badgeSz), crown, ScaleMode.ScaleToFit);
            }
            Texture2D govIcon = TabletopAssets.GovIcon(gov);
            if (govIcon != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(rect.xMax - badgeSz + 2f, rect.yMax - badgeSz + 2f, badgeSz, badgeSz), govIcon, ScaleMode.ScaleToFit);
            }

            GUI.color = prev;
        }

        private static Sprite[] GetOrBuildNativeFrames(NativeRealm realm)
        {
            if (realm == null) return null;
            int nameHash = string.IsNullOrEmpty(realm.RulerName) ? 0 : realm.RulerName.GetHashCode();
            bool isWise = realm.RulerAge >= 52;
            long key = ((long)realm.Id << 28)
                     ^ ((long)(nameHash & 0xFFFF) << 12)
                     ^ ((long)(realm.Tier & 7) << 6)
                     ^ ((long)(realm.Gov & 7) << 2)
                     ^ (isWise ? 1L : 0L);

            PortraitAnimCache cached;
            if (NativeCache.TryGetValue(key, out cached)) return cached.Frames;

            if (NativeCache.Count > 256) NativeCache.Clear();

            Sprite[] frames = BuildNativeFramesInternal(realm, nameHash, isWise);
            NativeCache[key] = new PortraitAnimCache { Frames = frames };
            return frames;
        }

        private static Sprite[] BuildNativeFramesInternal(NativeRealm realm, int nameHash, bool isWise)
        {
            try
            {
                if (AssetManager.actor_library == null) return null;
                ActorAsset human = AssetManager.actor_library.get("human");
                if (human == null || human.texture_asset == null) return null;

                ActorTextureSubAsset texAsset = human.texture_asset;
                bool isKing = realm.Tier >= 3;
                bool isWarrior = realm.Gov == CK3InstitutionSystem.GovNomad || realm.Gov == CK3InstitutionSystem.GovTribal;

                string chosenPath = null;
                if (isKing && !string.IsNullOrEmpty(texAsset.texture_path_king))
                    chosenPath = texAsset.texture_path_king;
                else if (isWarrior && !string.IsNullOrEmpty(texAsset.texture_path_warrior))
                    chosenPath = texAsset.texture_path_warrior;
                else if (!string.IsNullOrEmpty(texAsset.texture_path_leader))
                    chosenPath = texAsset.texture_path_leader;
                else
                    chosenPath = texAsset.texture_path_king;

                AnimationContainerUnit container = DynamicActorSpriteCreatorUI.getContainerForUI(
                    human, true, texAsset, null, false, null, chosenPath);
                if (container == null)
                {
                    container = DynamicActorSpriteCreatorUI.getContainerForUI(human, true, texAsset);
                }
                if (container == null) return null;

                Sprite[] baseFrames = ExtractBaseFrames(container);
                if (baseFrames == null || baseFrames.Length == 0) return null;

                ColorAsset colorAsset = FindClosestColorAsset(realm.Color);
                int phenIdx, phenShade;
                ResolvePhenotype(realm, nameHash, out phenIdx, out phenShade);

                // Deterministic sex & bounds-safe head variety (pass -1 so AnimationHelper bounds-checks cleanly!)
                uint h = (uint)(realm.Id * 2654435761u) ^ (uint)nameHash;
                ActorSex sex = ((h & 15u) == 0u) ? ActorSex.Female : ActorSex.Male;
                long syntheticActorId = 900000L + (long)realm.Id * 31L + (long)(h & 1023u);
                int headId = -1;

                Sprite[] outFrames = new Sprite[baseFrames.Length];
                for (int i = 0; i < baseFrames.Length; i++)
                {
                    if (baseFrames[i] == null) continue;
                    outFrames[i] = DynamicActorSpriteCreatorUI.getUnitSpriteForUI(
                        human, baseFrames[i], container,
                        true, sex, phenIdx, phenShade,
                        colorAsset, syntheticActorId, headId,
                        false, isKing, isWarrior, isWise);
                }
                return outFrames;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Native pixel portrait build fallback: " + ex.Message);
                return null;
            }
        }

        private static Sprite[] GetOrBuildActorFrames(Actor actor, Kingdom kingdom)
        {
            if (actor == null || !actor.isAlive() || actor.isRekt() || actor.asset == null) return null;

            int colorId = (kingdom != null && !kingdom.isRekt() && kingdom.getColor() != null) ? kingdom.getColor().index_id : 0;
            bool isKing = actor.isKing();
            bool isWise = actor.hasTrait("wise");
            long key = (actor.id << 16) ^ ((long)(colorId & 255) << 4) ^ (isKing ? 2L : 0L) ^ (isWise ? 1L : 0L);

            PortraitAnimCache cached;
            if (ActorCache.TryGetValue(key, out cached)) return cached.Frames;

            if (ActorCache.Count > 128) ActorCache.Clear();

            Sprite[] frames = BuildActorFramesInternal(actor, kingdom);
            ActorCache[key] = new PortraitAnimCache { Frames = frames };
            return frames;
        }

        private static Sprite[] BuildActorFramesInternal(Actor actor, Kingdom kingdom)
        {
            try
            {
                ActorAsset asset = actor.asset;
                if (asset == null) return null;

                if (asset.has_override_sprite)
                {
                    Sprite ov = asset.get_override_sprite(actor);
                    return ov != null ? new Sprite[] { ov } : null;
                }

                AnimationContainerUnit container = actor.animation_container;
                if (container == null)
                {
                    container = DynamicActorSpriteCreatorUI.getContainerForUI(actor);
                }
                if (container == null) return null;

                Sprite[] baseFrames = ExtractBaseFrames(container);
                if (baseFrames == null || baseFrames.Length == 0) return null;

                ColorAsset colorAsset = (kingdom != null && !kingdom.isRekt()) ? kingdom.getColor() : null;
                ActorData d = actor.data;
                bool isAdult = actor.isAdult();
                bool isKing = actor.isKing();
                bool isWarrior = actor.isWarrior();
                bool isWise = actor.hasTrait("wise");

                Sprite[] outFrames = new Sprite[baseFrames.Length];
                for (int i = 0; i < baseFrames.Length; i++)
                {
                    if (baseFrames[i] == null) continue;
                    outFrames[i] = DynamicActorSpriteCreatorUI.getUnitSpriteForUI(
                        asset, baseFrames[i], container,
                        isAdult, d.sex, d.phenotype_index, d.phenotype_shade,
                        colorAsset, d.id, d.head,
                        actor.isEgg(), isKing, isWarrior, isWise);
                }
                return outFrames;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Actor pixel portrait build fallback: " + ex.Message);
                return null;
            }
        }

        private static Sprite[] ExtractBaseFrames(AnimationContainerUnit container)
        {
            if (container == null) return null;
            if (container.idle != null && container.idle.frames != null && container.idle.frames.Length > 0)
                return container.idle.frames;
            if (container.walking != null && container.walking.frames != null && container.walking.frames.Length > 0)
                return container.walking.frames;
            return null;
        }

        private static void ResolvePhenotype(NativeRealm realm, int nameHash, out int phenIndex, out int shade)
        {
            string id = "skin_light";
            uint h = (uint)(realm.Id * 1103515245u + nameHash);
            shade = (int)(h & 3u);

            // Sub-Saharan Africa geographic check
            float nx = 0.5f, ny = 0.5f;
            CK3NativeWorldData data = CK3NativeEngine.Data;
            if (data != null && data.IsLoaded && realm.CapitalProvId >= 0 && realm.CapitalProvId < data.ProvCount)
            {
                nx = data.ProvCx[realm.CapitalProvId];
                ny = data.ProvCy[realm.CapitalProvId];
            }

            if (nx < 0.45f && ny < 0.34f)
            {
                id = ((h & 4u) == 0u) ? "skin_dark" : "skin_black";
            }
            else
            {
                switch (realm.ArchStyle)
                {
                    case CK3InstitutionSystem.ArchWestern:
                    case CK3InstitutionSystem.ArchByzantine:
                        id = ((h & 4u) == 0u) ? "skin_pale" : "skin_light";
                        break;
                    case CK3InstitutionSystem.ArchEastAsia:
                    case CK3InstitutionSystem.ArchJapanese:
                    case CK3InstitutionSystem.ArchSteppe:
                        id = ((h & 4u) == 0u) ? "skin_light" : "skin_medium";
                        break;
                    case CK3InstitutionSystem.ArchMENA:
                    case CK3InstitutionSystem.ArchSEAsia:
                        id = "skin_medium";
                        break;
                    case CK3InstitutionSystem.ArchIndian:
                        id = ((h & 4u) == 0u) ? "skin_medium" : "skin_dark";
                        break;
                    default:
                        id = "skin_light";
                        break;
                }
            }

            phenIndex = 0;
            if (AssetManager.phenotype_library != null)
            {
                PhenotypeAsset pa = AssetManager.phenotype_library.get(id);
                if (pa != null) phenIndex = pa.phenotype_index;
            }
        }

        private static ColorAsset FindClosestColorAsset(Color32 target)
        {
            if (AssetManager.kingdom_colors_library == null || AssetManager.kingdom_colors_library.list == null)
                return null;
            List<ColorAsset> list = AssetManager.kingdom_colors_library.list;
            if (list.Count == 0) return null;

            float tr = target.r / 255f;
            float tg = target.g / 255f;
            float tb = target.b / 255f;

            ColorAsset best = list[0];
            float bestDist = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                ColorAsset ca = list[i];
                if (ca == null) continue;
                Color c = ca.getColorMain();
                float dr = c.r - tr;
                float dg = c.g - tg;
                float db = c.b - tb;
                float d = dr * dr + dg * dg + db * db;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = ca;
                }
            }
            return best;
        }

        private static void EnsureFrameTextures()
        {
            if (_texturesBuilt) return;
            _texturesBuilt = true;

            // 1. Solid white base texture (tinted at draw time)
            _frameBgTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            _frameBgTex.SetPixels(new Color[] { Color.white, Color.white, Color.white, Color.white });
            _frameBgTex.Apply();

            // 2. Antique gold outer frame (16x16 with subtle bevel)
            _goldBorderTex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    bool outer = (x == 0 || x == 15 || y == 0 || y == 15);
                    Color c = outer
                        ? new Color(0.42f, 0.31f, 0.14f, 1f)
                        : new Color(0.84f, 0.68f, 0.36f, 1f);
                    _goldBorderTex.SetPixel(x, y, c);
                }
            }
            _goldBorderTex.Apply();

            // 3. Subtle 1px transparent-center inner border
            _frameInnerTex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    bool edge = (x == 0 || x == 31 || y == 0 || y == 31);
                    _frameInnerTex.SetPixel(x, y, edge ? Color.white : new Color(0f, 0f, 0f, 0f));
                }
            }
            _frameInnerTex.Apply();

            // 4. Radial soft portrait spotlight
            _vignetteTex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    float dx = (x - 15.5f) / 15.5f;
                    float dy = (y - 16.5f) / 15.5f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1.0f - dist * 0.92f);
                    _vignetteTex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            }
            _vignetteTex.Apply();
        }
    }
}
