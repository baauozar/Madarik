// The curl of the page turn: raw WebGL, no library, allowed in this lazy chunk only
// (owner, 2026-12-14). The sheet is a mesh bent round a cylinder that rolls across it. By the time it runs the ink covers
// the whole sheet, so its face is one colour and its back is the old paper colour. The shadow it casts on the page being
// revealed is a CSS gradient that page-turn.js moves with the fold (.turn__fold).
//
// No blocking GPU query during a turn: every answer the page waits for (the link result, a uniform's location) is a round
// trip to the GPU process, which is busy drawing the sheet then, and a trace showed one such wait of 90-150ms. So the
// probe, run when a switch is first hovered, focused or touched, compiles and checks the program while the page is idle,
// and the turn's program takes all its values as constant vertex attributes at locations fixed before linking.
import { meshSize, meshGrid, curlGeometry, curlFrame, canvasSize } from "./page-turn-logic.js";

// Attributes: p the mesh point (0, the only array), K = (cylinder axis along D, radius) (1, the only value that changes
// per frame), S the sheet size in CSS px (2), D the fold direction (3), F the ink (4), B the paper (5). The front darkens
// as it bends and in the contact shade before the fold (C: none at the start, so the first frame matches the flat sheet
// it replaces, full once the fold has moved one radius in); the back is lit by the bend.
const NAMES = ["p", "K", "S", "D", "F", "B"];
const VS = "attribute vec2 p,K,S,D;attribute vec3 F,B;varying float A,C;varying vec3 G,H;void main(){float u=dot(p,D),s=u-K.x,r=K.y,a=0.,z=0.;vec2 q=p;C=1.-.3*clamp((dot(S,D)+.6*r-K.x)/r,0.,1.)*exp(-max(-s,0.)/(r*1.8));if(s>0.){a=s/r;C=1.;float d;if(a<=3.14159){d=r*sin(a)-s;z=r-r*cos(a);}else{d=3.14159*r-s-s;z=2.*r;}q+=D*d;}A=min(a,3.14159);G=F;H=B;gl_Position=vec4((q/S*2.-1.)*vec2(1,-1),-z/2e3,1);}";
const FS = "precision mediump float;varying float A,C;varying vec3 G,H;void main(){gl_FragColor=vec4(gl_FrontFacing?G*(.7+.3*cos(A))*C:H*(.82+.18*sin(A)),1);}";
const LOSE = "WEBGL_lose_context";
const lose = (gl) => gl.getExtension(LOSE)?.loseContext();

// Compiles and links the program without asking for the result.
function program(gl) {
    const p = gl.createProgram();
    const shaders = [[35633, VS], [35632, FS]].map(([type, src]) => {
        const s = gl.createShader(type);
        gl.shaderSource(s, src);
        gl.compileShader(s);
        gl.attachShader(p, s);
        return s;
    });
    NAMES.forEach((name, i) => gl.bindAttribLocation(p, i, name));
    gl.linkProgram(p);
    return [p, shaders];
}

/**
 * Resolves true when this browser gives a WebGL context and links the curl's program (switched off, blocklisted, missing
 * or refused = the fallbacks). It waits a frame at a time while the browser compiles off the main thread
 * (KHR_parallel_shader_compile), so even the idle page never waits on the compile.
 */
export async function probe() {
    let gl;
    try {
        gl = document.createElement("canvas").getContext("webgl");
        if (!gl) return false;
        const [p] = program(gl);
        // COMPLETION_STATUS_KHR; about half a second of frames at most.
        for (let n = 0; gl.getExtension("KHR_parallel_shader_compile") && n < 30 && !gl.getProgramParameter(p, 37297); n++) {
            await new Promise(requestAnimationFrame);
        }
        return !!gl.getProgramParameter(p, 35714); // LINK_STATUS
    } catch {
        return false;
    } finally {
        if (gl) lose(gl); // also when program() threw
    }
}

/**
 * Builds the curl for a W × H sheet (CSS pixels): compiles the program (checked by probe()), uploads the mesh and sets
 * every fixed value now, so the turn itself only draws. front/back: [r, g, b] 0-1. Returns
 * { canvas, g, render(e), dispose(), lost }, or null without a context.
 */
export function createCurl(W, H, coarse, front, back) {
    const canvas = document.createElement("canvas");
    // Fine pointers draw at 1.5x at least (the 3 MP cap still applies): the compositor's downscale smooths the fold's edge
    // that multisampling no longer does. No multisampling there: on an integrated GPU it kept the GPU process 80-100% busy
    // at 120 Hz and dropped every third to fifth frame. Coarse pointers keep it: their backing store is capped at 1.5x, so
    // on a DPR 3 phone each unsmoothed step was two device pixels.
    [, canvas.width, canvas.height] = canvasSize(W, H, coarse ? devicePixelRatio : Math.max(devicePixelRatio, 1.5), coarse);
    const gl = canvas.getContext("webgl", { antialias: coarse });
    if (!gl) return null;
    const g = curlGeometry(W, H);
    const curl = { canvas, g, lost: false };
    canvas.addEventListener("webglcontextlost", () => { curl.lost = true; });
    let frees, idx;
    try {
        const [p, shaders] = program(gl);
        frees = [() => gl.deleteProgram(p), ...shaders.map((s) => () => gl.deleteShader(s))];
        gl.useProgram(p);
        gl.vertexAttrib2f(2, W, H);
        gl.vertexAttrib2f(3, g.dx, g.dy);
        gl.vertexAttrib3fv(4, front);
        gl.vertexAttrib3fv(5, back);
        const [cols, rows] = meshSize(coarse);
        let pos;
        [pos, idx] = meshGrid(cols, rows, W, H);
        // ARRAY_BUFFER and ELEMENT_ARRAY_BUFFER, STATIC_DRAW: enum values fixed by the WebGL 1 specification.
        [[34962, pos], [34963, idx]].forEach(([target, data]) => {
            const b = gl.createBuffer();
            gl.bindBuffer(target, b);
            gl.bufferData(target, data, 35044);
            frees.push(() => gl.deleteBuffer(b));
        });
        gl.enableVertexAttribArray(0);
        gl.vertexAttribPointer(0, 2, 5126, false, 0, 0); // FLOAT
        gl.enable(2929); // DEPTH_TEST, LESS: the part turned over lies above the flat part
    } catch (e) {
        // A build that throws half way still releases its context (the caller then uses a fallback).
        lose(gl);
        throw e;
    }

    /** Draws the curl at eased progress e (0 = the flat sheet, identical to the one it replaces). */
    curl.render = (e) => {
        if (curl.lost) return;
        const f = curlFrame(e, g);
        gl.clear(16640); // colour and depth
        gl.vertexAttrib2f(1, f.c, f.R);
        gl.drawElements(4, idx.length, 5123, 0); // TRIANGLES, UNSIGNED_SHORT
    };

    /** Frees the GPU objects and the context at once instead of waiting for the garbage collector. */
    curl.dispose = () => {
        if (!canvas.width) return;
        if (!curl.lost) {
            frees.forEach((free) => free());
            lose(gl);
        }
        canvas.width = canvas.height = 0;
    };
    return curl;
}
