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
            public string action = "enemy_rifle_aim";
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

        public List<Shot> shots = new List<Shot>();

        [Tooltip("Empty: the player stands in the gameplay pose, gun out. Or one of the game's player animations.")]
        public string playerClip = "";
        [Tooltip("Your own humanoid clip for the player (used when no game animation is picked).")]
        public AnimationClip playerCustomClip;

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
        [Tooltip("Plays when the mission starts; wave 1 starts when it ends.")]
        public bool intro;
        [Tooltip("The cutscene spawns wave 1's enemies, and they fight as wave 1 when it ends.")]
        public bool enemiesFromWave1 = true;

        public float Duration => shots.Sum(s => Mathf.Max(0.1f, s.duration));
    }
}
