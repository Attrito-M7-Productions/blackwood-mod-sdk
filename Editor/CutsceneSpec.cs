using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Blackwood.ModSdk.Editor
{
    /// <summary>The plan of one cutscene, kept next to its timeline. The kit rebuilds the timeline from it.</summary>
    public class CutsceneSpec : ScriptableObject
    {
        [Serializable]
        public class Shot
        {
            public string name = "Shot";
            public Vector3 fromPos;
            public Quaternion fromRot = Quaternion.identity;
            public Vector3 toPos;
            public Quaternion toRot = Quaternion.identity;
            [Range(5, 120)] public float fov = 40;
            [Min(0.1f)] public float duration = 4;
            [Tooltip("How the shot before turns into this one. Auto: a blend when the two cameras are close, a fade through black when they're far apart (a long blend flies the camera through walls).")]
            public Transition transition;
            [Tooltip("Seconds the blend or fade takes (0 = the kit picks: 1 s blend, 0.8 s fade).")]
            [Min(0)] public float blend;
        }

        public enum Transition { Auto, Cut, Blend, Fade }

        [Serializable]
        public class Enemy
        {
            [Tooltip("Body, gun and melee item (a Poolable_EnemyProperties asset; the Wave Kit makes one per enemy type).")]
            public ScriptableObject enemy;
            public int poolType;
            public Vector3 from;
            public Vector3 to;
            [Tooltip("Seconds into the cutscene the enemy starts walking.")]
            [Min(0)] public float start;
            public string walk = "enemy_walk_armed";
            [Tooltip("Your own humanoid walk (used when no game walk is picked). It needs root motion: the enemy moves as far as the clip does.")]
            public AnimationClip customWalk;
            public string action = "enemy_rifle_aim";
            [Tooltip("Your own humanoid clip after the walk (used when no game action is picked). It plays in place until the cutscene ends.")]
            public AnimationClip customAction;
            public bool facePlayer = true;
            [HideInInspector] public bool faceCamera;
            [HideInInspector] public bool fromWave;
        }

        [Serializable]
        public class Line
        {
            [TextArea] public string text;
            [Min(0)] public float start;
            [Min(0.3f)] public float duration = 3;
        }

        /// <summary>
        /// One thing the player does, after the step before it. A moving animation (walk, sprint) walks the player from
        /// where the step before ended to <see cref="to"/>; a standing one (idle, fix the cuff) plays where they are,
        /// turned to face <see cref="to"/>, for <see cref="duration"/> seconds. The first step starts at the cutscene's
        /// position, facing its forward.
        /// </summary>
        [Serializable]
        public class PlayerStep
        {
            [Tooltip("One of the game's animations (player, or any).")]
            public string clip = "player_idle";
            [Tooltip("Your own humanoid clip (used when no game animation is picked).")]
            public AnimationClip customClip;
            [Tooltip("Moving animation: where the player walks to. Standing one: what they turn to face.")]
            public Vector3 to;
            [Tooltip("Seconds a standing animation plays (a moving one takes as long as the walk). The last step holds to the end.")]
            [Min(0.1f)] public float duration = 2;
            [Tooltip("The player's guns are hidden during this step (an unarmed animation looks wrong with a gun in hand). They come back at the end.")]
            public bool hideGun;
        }

        public List<Shot> shots = new List<Shot>();

        [Tooltip("Empty: the player stands in the gameplay pose, gun out. Or one of the game's player animations.")]
        public string playerClip = "";
        [Tooltip("Your own humanoid clip for the player (used when no game animation is picked).")]
        public AnimationClip playerCustomClip;
        [Tooltip("The player as an actor: animations one after another, walking between marks, gun out or hidden. When there are steps, the single animation above isn't used. The player starts at the cutscene's spot and stays where the last step ends.")]
        public List<PlayerStep> playerSteps = new List<PlayerStep>();

        public bool PlayerActs => playerSteps.Count > 0;

        public List<Enemy> enemies = new List<Enemy>();

        public string title = "";
        public string subtitleUnderTitle = "";
        [Min(0)] public float titleStart = 1f;
        [Min(0.5f)] public float titleDuration = 4f;
        public int titleSize = 96;
        public float titleHeight = 0;

        public List<Line> subtitles = new List<Line>();

        [Tooltip("At the end the player's camera looks where the last shot looks, so gameplay picks up from that view.")]
        public bool handOver = true;
        [Tooltip("The player turns that way too (at the start, so they face it during the cutscene).")]
        public bool turnPlayer = true;
        [Tooltip("The last shot ends exactly where the game's camera will be, behind the player's shoulder, so there's no jump into gameplay. The kit sets the last shot's end view.")]
        public bool endOnPlayerCamera = true;
        [Tooltip("Fade in from black at the start.")]
        public bool fadeIn = true;

        [Tooltip("The player can skip it (the game's skip prompt).")]
        public bool skippable = true;
        [Tooltip("Plays before a wave: when that wave's stage starts, and the wave starts when it ends. Wave 1 = the mission intro.")]
        public bool intro;
        [Tooltip("The wave it plays before (1 = when the mission starts).")]
        [Min(1)] public int wave = 1;
        [Tooltip("The cutscene spawns that wave's enemies, and they fight as that wave when it ends.")]
        public bool enemiesFromWave1 = true;

        /// <summary>The wave it plays before, or 0 for none (always 0 in a time trial).</summary>
        public int BeforeWave => intro && race == RaceMoment.None ? Mathf.Max(1, wave) : 0;

        [Tooltip("Made by hand in the Timeline window, the way the game's own missions are: Build sets the cutscene up and wires it into the mission, but never touches its tracks, cameras or clips.")]
        public bool handMade;
        [Tooltip("Plays when the last wave is cleared, and the mission ends when it's over (not with an endless last wave).")]
        public bool outro;
        [Tooltip("Plays once, when the player walks into its trigger area (the 'Trigger Area' box under the cutscene: move and size it in the Scene view).")]
        public bool area;

        public enum Start { BeforeWave, LastWaveCleared, PlayerEntersArea, NothingStartsIt }

        /// <summary>What starts it in a wave mission (the fields above, one at a time).</summary>
        public Start StartsWhen
        {
            get => intro ? Start.BeforeWave : outro ? Start.LastWaveCleared : area ? Start.PlayerEntersArea : Start.NothingStartsIt;
            set { intro = value == Start.BeforeWave; outro = value == Start.LastWaveCleared; area = value == Start.PlayerEntersArea; }
        }

        public bool AfterLastWave => outro && !intro && race == RaceMoment.None;
        public bool OnArea => area && !intro && !outro && race == RaceMoment.None;

        public enum RaceMoment { None, BeforeTheRace, AtTheFinish }

        [Tooltip("Time trials: plays once the player is in the car, before the countdown; or when the car crosses the finish line, before the results (it's moved onto the car, so its shots are around the car). The player stays in the car; there are no enemies.")]
        public RaceMoment race;

        public float Duration => shots.Sum(s => Mathf.Max(0.1f, s.duration));
    }
}
