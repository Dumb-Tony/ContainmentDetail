/**
 * Babylon.js build of the spec scene.
 *
 * Uses @babylonjs/core with deep named imports rather than the UMD `babylonjs`
 * bundle. That is the fair modern comparison — the UMD package cannot be
 * tree-shaken at all and would make the bundle number meaningless.
 */

import { Engine } from "@babylonjs/core/Engines/engine";
import { Scene } from "@babylonjs/core/scene";
import { FreeCamera } from "@babylonjs/core/Cameras/freeCamera";
import { HemisphericLight } from "@babylonjs/core/Lights/hemisphericLight";
import { PointLight } from "@babylonjs/core/Lights/pointLight";
import { Color3, Color4, Vector3 } from "@babylonjs/core/Maths/math";
import { MeshBuilder } from "@babylonjs/core/Meshes/meshBuilder";
import { StandardMaterial } from "@babylonjs/core/Materials/standardMaterial";
import { SceneInstrumentation } from "@babylonjs/core/Instrumentation/sceneInstrumentation";
import type { Mesh } from "@babylonjs/core/Meshes/mesh";

import {
  ANIMATED,
  CAMERA,
  FLOORS,
  FOG,
  LIGHTS,
  PROPS,
  WALLS,
} from "./scene-spec";
import { startInstrumentation } from "./instrument";

const canvas = document.getElementById("view") as HTMLCanvasElement;

const engine = new Engine(canvas, true, { preserveDrawingBuffer: false }, true);
const scene = new Scene(engine);

const fogColour = Color3.FromHexString(
  `#${FOG.colour.toString(16).padStart(6, "0")}`,
);
scene.clearColor = new Color4(fogColour.r, fogColour.g, fogColour.b, 1);
scene.fogMode = Scene.FOGMODE_EXP2;
scene.fogDensity = FOG.density;
scene.fogColor = fogColour;

const camera = new FreeCamera(
  "camera",
  new Vector3(CAMERA.x, CAMERA.y, CAMERA.z),
  scene,
);
camera.setTarget(new Vector3(0, CAMERA.targetY, 0));

const ambient = new HemisphericLight("ambient", new Vector3(0, 1, 0), scene);
ambient.intensity = 0.12;

const structureMaterial = new StandardMaterial("structure", scene);
structureMaterial.diffuseColor = Color3.FromHexString("#8b9297");
structureMaterial.specularColor = new Color3(0.05, 0.05, 0.05);

const propMaterial = new StandardMaterial("prop", scene);
propMaterial.diffuseColor = Color3.FromHexString("#d8a33c");
propMaterial.specularColor = new Color3(0.1, 0.1, 0.1);

function addBoxes(boxes: typeof WALLS, material: StandardMaterial): void {
  boxes.forEach((box, index) => {
    const mesh = MeshBuilder.CreateBox(
      `box-${material.name}-${index}`,
      { width: box.w, height: box.h, depth: box.d },
      scene,
    );
    mesh.position.set(box.x, box.y, box.z);
    mesh.material = material;
  });
}

addBoxes(FLOORS, structureMaterial);
addBoxes(WALLS, structureMaterial);
addBoxes(PROPS, propMaterial);

const movingLights: PointLight[] = [];
LIGHTS.forEach((spec, index) => {
  const light = new PointLight(
    `light-${index}`,
    new Vector3(spec.x, spec.y, spec.z),
    scene,
  );
  light.diffuse = Color3.FromHexString(
    `#${spec.colour.toString(16).padStart(6, "0")}`,
  );
  light.intensity = spec.intensity;
  light.range = spec.range;
  if (spec.moving) movingLights.push(light);
});

const animated: Mesh = MeshBuilder.CreateBox(
  "animated",
  { size: ANIMATED.size },
  scene,
);
animated.position.set(ANIMATED.x, ANIMATED.y, ANIMATED.z);
const animatedMaterial = new StandardMaterial("animated", scene);
animatedMaterial.diffuseColor = Color3.FromHexString("#4fb9c4");
animated.material = animatedMaterial;

window.addEventListener("resize", () => engine.resize());

// Babylon has no public counter on Engine; draw calls come from
// SceneInstrumentation. Three exposes renderer.info for free, so this is a
// small asymmetry in Babylon's favour on bundle size — noted rather than
// hidden, though it is nowhere near large enough to matter at this margin.
const instrumentation = new SceneInstrumentation(scene);
instrumentation.captureFrameTime = true;

const instrument = startInstrumentation("babylon", () => ({
  drawCalls: instrumentation.drawCallsCounter.current,
  triangles: 0,
}));

let elapsed = 0;
scene.registerBeforeRender(() => {
  elapsed += 1 / 60;
  animated.rotation.y += 0.01;
  animated.rotation.x += 0.004;

  movingLights.forEach((light, index) => {
    const phase = elapsed + index * 2.1;
    light.position.x = Math.sin(phase * 0.6) * 12;
    light.position.z = Math.cos(phase * 0.4) * 5;
  });
});

engine.runRenderLoop(() => {
  scene.render();
  instrument.frame();
});
