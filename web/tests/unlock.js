// Loaded into the page by browser.js. It only ever has a simulated printer there.
import {Printer} from '../js/printer.js';
Printer.printingAllowed = true;
document.dispatchEvent(new Event('unlocked'));
