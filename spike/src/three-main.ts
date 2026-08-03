/**
 * Three.js build of the spec scene.
 *
 * Imports are deliberately named and narrow — Three's tree-shaking is one of
 * the things being measured, and a namespace import would defeat it and make
 * the comparison meaningless.
 */

import {
  AmbientLight,
  BoxGeometry,
  Color,
  FogExp2,
  Mesh,
  MeshStandardMaterial,
  PerspectiveCamera,
  PointLight,
  Scene,
  WebGLRenderer,
} from "three";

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

const renderer = new WebGLRenderer({ canvas, antialias: true });
renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2));
renderer.setSize(window.innerWidth, window.innerHeight);

const scene = new Scene();
scene.background = new Color(FOG.colour);
scene.fog = new FogExp2(FOG.colour, FOG.density);

const camera = new PerspectiveCamera(
  60,
  window.innerWidth / window.innerHeight,
  0.1,
  200,
);
camera.position.set(CAMERA.x, CAMERA.y, CAMERA.z);
camera.lookAt(0, CAMERA.targetY, 0);

scene.add(new AmbientLight(0xffffff, 0.12));

const structureMaterial = new MeshStandardMaterial({
  color: 0x8b9297,
  roughness: 0.9,
  metalness: 0.05,
});
const propMaterial = new MeshStandardMaterial({
  color: 0xd8a33c,
  roughness: 0.7,
  metalness: 0.1,
});

function addBoxes(boxes: typeof WALLS, material: MeshStandardMaterial): void {
  for (const box of boxes) {
    const mesh = new Mesh(new BoxGeometry(box.w, box.h, box.d), material);
    mesh.position.set(box.x, box.y, box.z);
    scene.add(mesh);
  }
}

addBoxes(FLOORS, structureMaterial);
addBoxes(WALLS, structureMaterial);
addBoxes(PROPS, propMaterial);

const movingLights: PointLight[] = [];
for (const spec of LIGHTS) {
  const light = new PointLight(spec.colour, spec.intensity, spec.range, 2);
  light.position.set(spec.x, spec.y, spec.z);
  scene.add(light);
  if (spec.moving) movingLights.push(light);
}

const animated = new Mesh(
  new BoxGeometry(ANIMATED.size, ANIMATED.size, ANIMATED.size),
  new MeshStandardMaterial({ color: 0x4fb9c4, roughness: 0.4, metalness: 0.3 }),
);
animated.position.set(ANIMATED.x, ANIMATED.y, ANIMATED.z);
scene.add(animated);

window.addEventListener("resize", () => {
  camera.aspect = window.innerWidth / window.innerHeight;
  camera.updateProjectionMatrix();
  renderer.setSize(window.innerWidth, window.innerHeight);
});

const instrument = startInstrumentation("three", () => ({
  drawCalls: renderer.info.render.calls,
  triangles: renderer.info.render.triangles,
}));

let elapsed = 0;
renderer.setAnimationLoop(() => {
  elapsed += 1 / 60;
  animated.rotation.y += 0.01;
  animated.rotation.x += 0.004;

  movingLights.forEach((light, index) => {
    const phase = elapsed + index * 2.1;
    light.position.x = Math.sin(phase * 0.6) * 12;
    light.position.z = Math.cos(phase * 0.4) * 5;
  });

  renderer.render(scene, camera);
  instrument.frame();
});
