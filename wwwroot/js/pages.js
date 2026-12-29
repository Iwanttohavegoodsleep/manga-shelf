/** One manga page: its picture, a note while it loads, and a second try if it fails. */

export function fillPage(element, url, number) {
  element.innerHTML = `<span class="wait">Loading page ${number}</span><img src="${url}" alt="Page ${number}">`;
  const [wait, image] = element.children;
  let tries = 0;
  image.addEventListener("error", () => {
    if (++tries > 1) {
      wait.textContent = "This page didn't load.";
      image.remove();
      return;
    }
    setTimeout(() => image.isConnected && (image.src = `${url}?again`), 900);
  });
  return image;
}
