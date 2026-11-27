using System;
using Alta.Global;
using Alta.Impact;
using UnityEngine;

namespace RawAndWriggling.Feedback
{
    /// <summary>
    /// Plays native ATT eating crunch, Spriggull flail/cut-off squawks, and feather/eating particle bursts.
    /// All audio and VFX calls are guarded against headless server runs.
    /// </summary>
    internal static class EatingAndSquawkFeedback
    {
        public static AudioControl PlayHeldSquawk(GameObject spriggullRoot)
        {
            if (ApplicationManager.IsHeadless || spriggullRoot == null)
                return null;

            try
            {
                AudioManager audio = AudioManager.Instance;
                if (audio != null)
                {
                    SoundEffectSet set = audio.Resolve(null, SoundEffect.SpriggullFlail, spriggullRoot);
                    if (set == null)
                        set = audio.Resolve(null, SoundEffect.SpriggullAlert, spriggullRoot);

                    if (set != null)
                    {
                        audio.PlaySoundEffectOnObject(
                            set,
                            spriggullRoot,
                            spriggullRoot,
                            out AudioControl control,
                            Array.Empty<ISoundProperty>());
                        return control;
                    }
                }

                SoundSource soundSource = spriggullRoot.GetComponentInChildren<SoundSource>();
                if (soundSource != null)
                    soundSource.Play();
            }
            catch
            {
                // Ignore Wwise/audio initialization errors.
            }

            return null;
        }

        public static void StopAudioControl(AudioControl control)
        {
            if (control == null)
                return;

            try
            {
                control.Stop();
            }
            catch
            {
                // Ignore if already exhausted/disposed.
            }
        }

        public static void PlayEatCrunchAndCutoffSquawk(
            GameObject spriggullRoot,
            Vector3 mouthPos,
            GameObject callerObject,
            AudioControl activeSquawk,
            Action<AudioControl, float> scheduleStop)
        {
            if (ApplicationManager.IsHeadless)
                return;

            StopAudioControl(activeSquawk);

            try
            {
                AudioManager audio = AudioManager.Instance;
                if (audio == null)
                    return;

                GameObject context = callerObject != null ? callerObject : spriggullRoot;
                if (context == null)
                    return;

                SoundEffectSet biteSet = audio.Resolve(null, SoundEffect.Bite, context);
                if (biteSet != null)
                {
                    audio.PlaySoundEffectAt(biteSet, mouthPos, context, Array.Empty<ISoundProperty>());
                }

                if (spriggullRoot != null)
                {
                    SoundEffectSet squawkSet = audio.Resolve(null, SoundEffect.SpriggullAlert, spriggullRoot);
                    if (squawkSet == null)
                        squawkSet = audio.Resolve(null, SoundEffect.SpriggullFlail, spriggullRoot);

                    if (squawkSet != null)
                    {
                        audio.PlaySoundEffectAt(
                            squawkSet,
                            mouthPos,
                            context,
                            out AudioControl cutOffControl,
                            Array.Empty<ISoundProperty>());

                        if (cutOffControl != null)
                            scheduleStop?.Invoke(cutOffControl, 0.16f);
                    }
                }
            }
            catch
            {
                // Ignore audio errors.
            }
        }

        public static void SpawnEatingParticles(GameObject spriggullRoot, Vector3 mouthPos, Vector3 headForward)
        {
            if (ApplicationManager.IsHeadless)
                return;

            Vector3 safeFwd = headForward.sqrMagnitude > 1e-4f ? headForward.normalized : Vector3.forward;

            // 1. Trigger ATT's native ImpactDetector effects on the Spriggull at mouth position (feathers/impact puffs).
            if (spriggullRoot != null)
            {
                try
                {
                    ImpactDetector detector = spriggullRoot.GetComponentInChildren<ImpactDetector>();
                    if (detector != null && detector.Settings != null)
                    {
                        Collider col = spriggullRoot.GetComponentInChildren<Collider>();
                        var syntheticHit = new ImpactHit(
                            baseHealthDamage: 0f,
                            baseCrippleDamage: 0f,
                            multipliers: 1f,
                            effectiveness: 1.0f,
                            detector: detector,
                            impactType: ImpactType.Blunt,
                            point: mouthPos,
                            normal: -safeFwd,
                            direction: safeFwd,
                            struckCollider: col,
                            wielder: null,
                            playerWielder: null);

                        detector.Settings.PlayEffects(syntheticHit, 1.0f);
                    }
                }
                catch
                {
                    // Continue to procedural particle burst fallback.
                }
            }

            // 2. Spawn a clean self-destroying particle burst at the mouth position.
            try
            {
                var burstGo = new GameObject("RawAndWriggling_EatBurst");
                burstGo.transform.position = mouthPos;
                burstGo.transform.rotation = Quaternion.LookRotation(safeFwd, Vector3.up);

                ParticleSystem ps = burstGo.AddComponent<ParticleSystem>();
                ParticleSystem.MainModule main = ps.main;
                main.duration = 0.25f;
                main.loop = false;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.70f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.045f);
                main.gravityModifier = 0.40f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(0.88f, 0.74f, 0.56f, 1.0f),
                    new Color(0.76f, 0.30f, 0.24f, 1.0f));

                ParticleSystem.EmissionModule emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0.0f, 18) });

                ParticleSystem.ShapeModule shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.06f;

                ParticleSystemRenderer renderer = burstGo.GetComponent<ParticleSystemRenderer>();
                if (renderer != null)
                {
                    Shader shader = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
                    if (shader != null)
                        renderer.material = new Material(shader);
                }

                ps.Play();
                UnityEngine.Object.Destroy(burstGo, 1.5f);
            }
            catch
            {
                // Ignore VFX creation errors.
            }
        }
    }
}
