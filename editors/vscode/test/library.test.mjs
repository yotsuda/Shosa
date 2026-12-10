// Shosa's characters as a part of another program's page (src/preview/library.js, DESIGN.md 152): dist/characters.js
// sets globalThis.ShosaCharacters, takes three.js and three-vrm from the page (globalThis.ShosaCharactersDeps), and does
// not carry them itself. Run after `npm run build`.
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { test } from 'node:test';
import vm from 'node:vm';
import * as THREE from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import * as VRM from '@pixiv/three-vrm';

const file = new URL('../dist/characters.js', import.meta.url);

test('the script is the characters alone: no three.js inside it', { skip: !existsSync(file) && 'run npm run build first' }, () => {
  const text = readFileSync(file, 'utf8');
  assert.ok(text.length < 200_000, `${text.length} bytes`);
  assert.ok(!text.includes('WebGLRenderer'), 'three.js is the page\'s own');
});

test('with the page\'s three.js it gives version 1 and the two makers', { skip: !existsSync(file) && 'run npm run build first' }, () => {
  const context = vm.createContext({ ShosaCharactersDeps: { three: THREE, GLTFLoader: { GLTFLoader }, vrm: VRM }, console });
  context.globalThis = context;
  vm.runInContext(readFileSync(file, 'utf8'), context);
  const lib = context.ShosaCharacters;
  assert.equal(lib.version, 1);
  assert.equal(typeof lib.createCharacters, 'function');
  assert.equal(typeof lib.createJuggle, 'function');
  // Made of the page's three.js: what it puts in a scene is the page's kind of object.
  const scene = new THREE.Scene();
  const characters = lib.createCharacters(scene, () => {});
  for (const name of ['dress', 'setFile', 'pose', 'clear', 'any', 'problems', 'setVisible', 'isDressed', 'palms', 'forearms', 'points', 'report'])
    assert.equal(typeof characters[name], 'function', name);
  const juggle = lib.createJuggle(scene);
  for (const name of ['pose', 'clear', 'points'])
    assert.equal(typeof juggle[name], 'function', name);
});

test('without the page\'s three.js it says what to set', { skip: !existsSync(file) && 'run npm run build first' }, () => {
  const context = vm.createContext({ console });
  context.globalThis = context;
  assert.throws(() => vm.runInContext(readFileSync(file, 'utf8'), context), /ShosaCharactersDeps/);
});
