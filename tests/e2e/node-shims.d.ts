declare module 'node:crypto' {
  export interface Hash {
    update(data: Uint8Array | string): this;
    digest(encoding: 'hex'): string;
  }
  export function createHash(algorithm: string): Hash;
}

declare module 'node:fs/promises' {
  export function readFile(path: string): Promise<Uint8Array>;
}

declare module 'node:path' {
  export function resolve(...paths: string[]): string;
}

declare const __dirname: string;
declare const process: { env: Record<string, string | undefined> };
