using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Development tool ("--models file.png --only f16,f15"): draws jets from five sides on one sheet, to check their shapes.</summary>
public sealed partial class ModelSheet : SubViewport
{
    private const float Wide = 21, High = 21 * 440 / 760f;
    private readonly string[] ids;
    private int frames;

    public ModelSheet(string[] ids) => this.ids = ids;

    public override void _Ready()
    {
        (float Yaw, float Pitch, bool Wheels, float Fit)[] sides =
        {
            (0.62f, 0.32f, true, 1), (Mathf.Pi - 0.6f, 0.38f, false, 1), (0.9f, -0.45f, false, 1),
            (Mathf.Pi / 2, 0, true, 1), (0, Mathf.Pi / 2, false, 0.58f), (0, 0, true, 0.8f),
        };
        int rows = ids.Length * 2;
        Size = new Vector2I(3 * 760, rows * 440);
        OwnWorld3D = true;
        Msaa3D = Msaa.Msaa4X;
        RenderTargetUpdateMode = UpdateMode.Always;
        var air = new AirView(null!);
        AddChild(air);
        air.SetTime(10.2);
        air.Environment.BackgroundMode = Godot.Environment.BGMode.Color;
        air.Environment.BackgroundColor = new Color(0.42f, 0.47f, 0.53f);
        air.Environment.TonemapExposure = 0.55f;
        air.Sun.DirectionalShadowMaxDistance = 400;
        air.Sun.Rotation = new Vector3(-0.8f, 0.5f, 0);
        for (int row = 0; row < ids.Length; row++)
        {
            JetDefinition def = JetCatalog.Get(ids[row]);
            float fit = Wide * 0.96f / (float)Math.Max(JetDesign.Get(def.Id).Length, JetDesign.Get(def.Id).Span);
            for (int k = 0; k < sides.Length; k++)
            {
                var (yaw, pitch, wheels, share) = sides[k];
                JetModel m = JetBuilder.Build(def, new JetLook(Number: "27"), air);
                var pose = new Aircraft(def);
                pose.Reset(new Vec3(), new Quat(), wheels ? 0 : 330, 0.5, wheels);
                pose.Flight.Telemetry.Mach = wheels ? 0 : 1;
                var stand = new Node3D { Position = new Vector3((k % 3 - 1) * Wide, ((rows - 1) / 2f - row * 2 - k / 3) * High, 0), Basis = new Basis(Vector3.Right, pitch) * new Basis(Vector3.Up, yaw + Mathf.Pi), Scale = Vector3.One * fit * share };
                stand.AddChild(m.Root);
                AddChild(stand);
                m.Pose(pose, 1);
            }
        }
        AddChild(new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = rows * High, Position = new Vector3(0, 0, 60), Near = 1, Far = 140, Current = true });
    }

    /// <summary>True when the picture is saved.</summary>
    public bool Save(string path)
    {
        if (++frames < 6) return false;
        GetTexture().GetImage().SavePng(path);
        return true;
    }
}