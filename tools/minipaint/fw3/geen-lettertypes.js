// Lettertypes van Google worden niet opgehaald.
export default { load: options => options.fontinactive?.(options.google?.families?.[0] ?? '') };
