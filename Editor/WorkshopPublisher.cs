using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Steamworks;
using UnityEditor;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>
    /// Publishes a mod to the Steam Workshop from the editor (Steamworks ISteamUGC). The first publish creates the item
    /// and stores its id in the mod definition; every publish after that updates the same item. Needs the Steam client
    /// running and logged in to an account that owns the game. Steam is started for the upload and shut down after.
    /// The game installs the item exactly as uploaded: the built mod folder (mod.json + bundles + preview).
    /// </summary>
    [InitializeOnLoad]
    public static class WorkshopPublisher
    {
        public enum Stage { Idle, Creating, Uploading, Done, Failed }

        public static Stage State { get; private set; }
        public static string Message { get; private set; } = "";
        public static float Progress { get; private set; }
        public static bool Busy => State == Stage.Creating || State == Stage.Uploading;
        /// <summary>The upload finished but the account hasn't accepted the Workshop agreement: the item stays hidden.</summary>
        public static bool NeedsLegalAgreement { get; private set; }
        /// <summary>The mod being published. Reloaded from its path when Unity unloads it (building the mod opens its
        /// scenes, which unloads assets nothing in the editor holds on to).</summary>
        public static ModDefinition Current
        {
            get
            {
                if (current == null && !string.IsNullOrEmpty(currentPath)) current = AssetDatabase.LoadAssetAtPath<ModDefinition>(currentPath);
                return current;
            }
            private set { current = value; currentPath = value != null ? AssetDatabase.GetAssetPath(value) : null; }
        }
        static ModDefinition current;
        static string currentPath;

        public const string LegalAgreementUrl = "https://steamcommunity.com/sharedfiles/workshoplegalagreement";
        const long MaxPreviewBytes = 1024 * 1024;   // Steam refuses bigger previews
        const int MaxTitle = 128, MaxDescription = 8000;

        static uint appId;
        static string contentDir, previewPath, changeNote, category;
        static bool steamUp, appIdFileOurs, reloadLocked;
        static UGCUpdateHandle_t update = UGCUpdateHandle_t.Invalid;
        static CallResult<CreateItemResult_t> created;
        static CallResult<SubmitItemUpdateResult_t> submitted;

        static WorkshopPublisher()
        {
            AssemblyReloadEvents.beforeAssemblyReload += StopSteam;
            EditorApplication.quitting += StopSteam;
        }

        public static string ItemUrl(ulong id) => "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id;

        /// <summary>The Workshop tag for mod.json's category; the same tags are set up on the game's Workshop.</summary>
        public static string Tag(string categoryId)
        {
            switch (categoryId)
            {
                case "missions": return "Custom Missions";
                case "waves": return "Wave Based Missions";
                case "maps": return "Maps";
                default: return "Others";
            }
        }

        /// <summary>Builds the mod and starts the upload. null = started (watch State), otherwise why not.</summary>
        public static string Publish(ModDefinition def, string note, out BuildResult built)
        {
            built = null;
            if (Busy) return "A Workshop upload is already running.";
            if (def == null) return "No mod selected.";
            if (Application.platform != RuntimePlatform.WindowsEditor) return "Publishing to the Workshop needs the Windows editor.";
            uint app = SdkInfo.Load().steamAppId;
            if (app == 0) return "This SDK has no Steam app id. Update the SDK.";

            // the path first: building opens the mod's scenes, which can unload this definition
            string defPath = AssetDatabase.GetAssetPath(def);
            built = ModBuilder.Build(def);
            if (!built.success) return "Build failed: " + built.error;
            if (def == null) def = AssetDatabase.LoadAssetAtPath<ModDefinition>(defPath);
            if (def == null) return "The mod definition couldn't be reloaded after the build: " + defPath;

            var dir = Path.GetFullPath(built.outputFolder);
            string preview = string.IsNullOrEmpty(built.manifest.preview) ? null : Path.Combine(dir, built.manifest.preview);
            if (preview != null)
            {
                long size = new FileInfo(preview).Length;
                if (size > MaxPreviewBytes)
                    return $"The preview image is {size / 1024} KB, the Workshop takes 1024 KB at most. Save it smaller (a JPG works well) and publish again.";
            }

            var err = StartSteam(app);
            if (err != null) return err;

            appId = app; current = def; currentPath = defPath; contentDir = dir; previewPath = preview; changeNote = note ?? ""; category = built.manifest.category;
            Progress = 0f; NeedsLegalAgreement = false;
            // a script reload mid-upload would drop the callbacks and leave Steam running
            if (!reloadLocked) { EditorApplication.LockReloadAssemblies(); reloadLocked = true; }

            if (def.workshopId == 0)
            {
                State = Stage.Creating;
                Message = "Creating the Workshop item...";
                created = CallResult<CreateItemResult_t>.Create(OnCreated);
                created.Set(SteamUGC.CreateItem(new AppId_t(app), EWorkshopFileType.k_EWorkshopFileTypeCommunity));
            }
            else Submit(false);
            return null;
        }

        static void OnCreated(CreateItemResult_t r, bool ioFailure)
        {
            if (ioFailure || r.m_eResult != EResult.k_EResultOK)
            {
                Fail("Steam couldn't create the Workshop item: " + Explain(ioFailure ? EResult.k_EResultIOFailure : r.m_eResult));
                return;
            }
            ulong id = r.m_nPublishedFileId.m_PublishedFileId;
            Debug.Log($"[Mod SDK] Created Workshop item {id}.");
            try
            {
                var def = Current;
                if (def == null) { Fail($"The mod definition couldn't be found after the item was created. Workshop item {id} is empty: set it as the Workshop Id and publish again."); return; }
                // stored straight away: if the upload fails, the next publish updates this item instead of making another
                Undo.RecordObject(def, "Workshop item id");
                def.workshopId = id;
                def.workshopUploaded = false;   // a new item is empty until this upload lands
                EditorUtility.SetDirty(def);
                AssetDatabase.SaveAssets();
                if (r.m_bUserNeedsToAcceptWorkshopLegalAgreement) NeedsLegalAgreement = true;
                Submit(true);
            }
            // an exception here would leave the publisher waiting forever
            catch (Exception e) { Debug.LogException(e); Fail($"Workshop item {id} was created but the upload didn't start: {e.Message}"); }
        }

        static void Submit(bool isNew)
        {
            update = SteamUGC.StartItemUpdate(new AppId_t(appId), new PublishedFileId_t(Current.workshopId));
            if (update == UGCUpdateHandle_t.Invalid) { Fail("Steam refused to start the update."); return; }

            var title = string.IsNullOrWhiteSpace(Current.displayName) ? Current.modId : Current.displayName;
            SteamUGC.SetItemTitle(update, Clip(title, MaxTitle));
            SteamUGC.SetItemDescription(update, Clip(ToBbCode(Current.description), MaxDescription));
            SteamUGC.SetItemContent(update, contentDir);
            if (previewPath != null) SteamUGC.SetItemPreview(update, previewPath);
            SteamUGC.SetItemTags(update, new List<string> { Tag(category) });
            SteamUGC.SetItemMetadata(update, JsonUtility.ToJson(new ItemMeta { id = Current.modId, version = Current.version }));
            // visibility until the first upload lands (a retry into an empty item too); after that it's whatever the
            // author set on the item page
            if (isNew || !Current.workshopUploaded) SteamUGC.SetItemVisibility(update, Visibility(Current.workshopVisibility));

            var note = string.IsNullOrWhiteSpace(changeNote) ? "Version " + Current.version : changeNote.Trim();
            submitted = CallResult<SubmitItemUpdateResult_t>.Create(OnSubmitted);
            submitted.Set(SteamUGC.SubmitItemUpdate(update, note));
            State = Stage.Uploading;
            Message = "Uploading...";
        }

        static void OnSubmitted(SubmitItemUpdateResult_t r, bool ioFailure)
        {
            try { Submitted(r, ioFailure); }
            catch (Exception e) { Debug.LogException(e); Fail("The upload ended with an error: " + e.Message); }
        }

        static void Submitted(SubmitItemUpdateResult_t r, bool ioFailure)
        {
            update = UGCUpdateHandle_t.Invalid;
            if (r.m_bUserNeedsToAcceptWorkshopLegalAgreement) NeedsLegalAgreement = true;
            if (ioFailure || r.m_eResult != EResult.k_EResultOK)
            {
                var res = ioFailure ? EResult.k_EResultIOFailure : r.m_eResult;
                Fail(res == EResult.k_EResultFileNotFound
                    ? $"Workshop item {Current.workshopId} doesn't exist any more or isn't yours. Clear Workshop Id in the mod definition to publish it as a new item."
                    : "The upload failed: " + Explain(res));
                return;
            }
            if (!Current.workshopUploaded)
            {
                Undo.RecordObject(Current, "Workshop uploaded");
                Current.workshopUploaded = true;
                EditorUtility.SetDirty(Current);
                AssetDatabase.SaveAssets();
            }
            Progress = 1f;
            State = Stage.Done;
            Message = $"Published {Current.modId} {Current.version} to the Workshop (item {Current.workshopId})." +
                      (NeedsLegalAgreement ? "\nAccept the Steam Workshop agreement, or the item stays hidden from everyone." : "");
            Debug.Log("[Mod SDK] " + Message);
            StopSteamLater();
        }

        static void Tick()
        {
            if (!steamUp) return;
            SteamAPI.RunCallbacks();
            if (State != Stage.Uploading || update == UGCUpdateHandle_t.Invalid) return;
            var s = SteamUGC.GetItemUpdateProgress(update, out ulong done, out ulong total);
            switch (s)
            {
                case EItemUpdateStatus.k_EItemUpdateStatusPreparingConfig: Message = "Preparing..."; break;
                case EItemUpdateStatus.k_EItemUpdateStatusPreparingContent: Message = "Reading the mod files..."; break;
                case EItemUpdateStatus.k_EItemUpdateStatusUploadingContent: Message = "Uploading the mod..."; break;
                case EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile: Message = "Uploading the preview..."; break;
                case EItemUpdateStatus.k_EItemUpdateStatusCommittingChanges: Message = "Saving on Steam..."; break;
            }
            if (s == EItemUpdateStatus.k_EItemUpdateStatusUploadingContent && total > 0) Progress = (float)done / total;
        }

        static void Fail(string why)
        {
            State = Stage.Failed;
            Message = why;
            Debug.LogError("[Mod SDK] Workshop: " + why);
            StopSteamLater();
        }

        // Done and Fail run inside a Steam callback (RunCallbacks -> OnCreated/OnSubmitted). Shutting Steam down there
        // pulls the API out from under the dispatcher, which then frees the callback and crashes the editor
        // (SteamAPI_ManualDispatch_FreeLastCallback). Shut down on the next editor tick instead.
        static void StopSteamLater()
        {
            EditorApplication.delayCall -= StopSteam;
            EditorApplication.delayCall += StopSteam;
        }

        // ------------------------------------------------------------------ Steam session

        static string StartSteam(uint app)
        {
            if (steamUp) return null;
            // launched from the editor, not from Steam: SteamAPI reads the app id from steam_appid.txt in the working
            // folder, which is the project folder
            var file = Path.GetFullPath("steam_appid.txt");
            if (File.Exists(file))
            {
                if (File.ReadAllText(file).Trim() != app.ToString())
                    return $"steam_appid.txt in the project folder holds another app id. Delete it (Blackwood is {app}) and publish again.";
            }
            else { File.WriteAllText(file, app.ToString()); appIdFileOurs = true; }

            string steamErr;
            ESteamAPIInitResult res;
            try { res = SteamAPI.InitEx(out steamErr); }
            catch (DllNotFoundException) { DropAppIdFile(); return "steam_api64.dll didn't load. Reimport the Blackwood Mod SDK package."; }
            if (res != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
            {
                DropAppIdFile();
                return res == ESteamAPIInitResult.k_ESteamAPIInitResult_NoSteamClient
                    ? "Steam isn't running. Start Steam, log in with the account that owns Blackwood, and publish again."
                    : "Steam didn't start for Blackwood: " + (string.IsNullOrEmpty(steamErr) ? res.ToString() : steamErr) +
                      "\nThe logged in Steam account has to own the game.";
            }
            steamUp = true;
            EditorApplication.update += Tick;
            return null;
        }

        static void StopSteam()
        {
            if (steamUp)
            {
                EditorApplication.update -= Tick;
                SteamAPI.Shutdown();
                steamUp = false;
            }
            DropAppIdFile();
            if (reloadLocked) { EditorApplication.UnlockReloadAssemblies(); reloadLocked = false; }
        }

        static void DropAppIdFile()
        {
            if (!appIdFileOurs) return;
            appIdFileOurs = false;
            try { File.Delete(Path.GetFullPath("steam_appid.txt")); } catch (IOException) { }
        }

        // ------------------------------------------------------------------ helpers

        [Serializable] class ItemMeta { public string id; public string version; }

        static ERemoteStoragePublishedFileVisibility Visibility(ModDefinition.WorkshopVisibility v)
        {
            switch (v)
            {
                case ModDefinition.WorkshopVisibility.Public: return ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic;
                case ModDefinition.WorkshopVisibility.FriendsOnly: return ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly;
                case ModDefinition.WorkshopVisibility.Unlisted: return ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted;
                default: return ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate;
            }
        }

        static string Explain(EResult r)
        {
            switch (r)
            {
                case EResult.k_EResultNotLoggedOn: return "Steam isn't logged in.";
                case EResult.k_EResultInsufficientPrivilege: return "this account can't upload to the Workshop right now (restricted or banned).";
                case EResult.k_EResultBanned: return "this account can't upload to the Workshop (banned).";
                case EResult.k_EResultTimeout: return "Steam timed out. Try again.";
                case EResult.k_EResultServiceUnavailable: return "the Workshop is down or not enabled for this game yet.";
                case EResult.k_EResultLimitExceeded: return "over the Steam Cloud quota, or the preview is too big.";
                case EResult.k_EResultFileNotFound: return "a file wasn't found (the mod folder or the preview).";
                case EResult.k_EResultDuplicateRequest: return "an upload for this item is already in progress.";
                case EResult.k_EResultAccessDenied: return "access denied (not the item's owner, or the Workshop agreement isn't accepted).";
                case EResult.k_EResultIOFailure: return "lost the connection to Steam. Try again.";
                default: return r.ToString();
            }
        }

        static string Clip(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s ?? "" : s.Substring(0, max);

        // the in-game card uses Unity rich text; the Workshop page uses BBCode
        static string ToBbCode(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"<(/?)(b|i|u)>", "[$1$2]", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"</?(color|size|material|quad)[^>]*>", "", RegexOptions.IgnoreCase);
        }
    }
}
