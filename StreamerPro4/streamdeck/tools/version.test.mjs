// node --test tools/  — el orden de las versiones del plugin (tools/version.mjs).
import { test } from "node:test";
import assert from "node:assert/strict";
import { versionPara, comparar } from "./version.mjs";

const rama = (run, ultima) => versionPara("refs/heads/sp4-acciones", String(run), ultima);
const tag = (t) => versionPara(`refs/tags/${t}`, "999", null);
const mayor = (a, b) => assert.ok(comparar(a, b) > 0, `${a} debería ser mayor que ${b}`);

test("etiquetas", () => {
	assert.equal(tag("v4.0.0-beta.6"), "4.0.6.0");
	assert.equal(tag("v4.0.0-beta.7"), "4.0.7.0");
	assert.equal(tag("v4.0.0"), "4.0.1999.0");
	assert.equal(tag("v4.0.1-beta.1"), "4.0.2001.0");
	assert.throws(() => tag("v4.0.0-rc.1"));
});

test("ramas entre la beta publicada y la siguiente", () => {
	assert.equal(rama(18, "v4.0.0-beta.6"), "4.0.6.18");
	mayor(rama(18, "v4.0.0-beta.6"), tag("v4.0.0-beta.6"));
	mayor(tag("v4.0.0-beta.7"), rama(99999, "v4.0.0-beta.6"));
	mayor(rama(19, "v4.0.0-beta.6"), rama(18, "v4.0.0-beta.6"));
	mayor(rama(1, "v4.0.0-beta.7"), rama(99999, "v4.0.0-beta.6"));
	mayor(rama(1, "v4.0.0-beta.6"), "0.2.0.0"); // el reempaque a mano que tiene Marcos
});

test("la final por encima de todas sus betas y por debajo de la siguiente", () => {
	mayor(tag("v4.0.0"), tag("v4.0.0-beta.1998"));
	mayor(tag("v4.0.0"), rama(99999, "v4.0.0-beta.1998"));
	mayor(rama(1, "v4.0.0"), tag("v4.0.0"));
	mayor(tag("v4.0.1-beta.1"), rama(99999, "v4.0.0"));
	mayor(tag("v4.1.0-beta.1"), tag("v4.0.9"));
});

test("sin etiquetas v4 y local", () => {
	assert.equal(rama(18, null), "0.2.18.0");
	assert.equal(versionPara("refs/heads/x", undefined, "v4.0.0-beta.6"), null);
	assert.equal(rama(18, "otra-cosa"), "0.2.18.0");
});
