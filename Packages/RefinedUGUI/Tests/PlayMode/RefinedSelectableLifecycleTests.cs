using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedSelectableLifecycleTests
    {
        [UnityTest]
        public IEnumerator DisableMidPress_CancelsPressAndHover()
        {
            var gameObject = new GameObject("Button");
            var button = gameObject.AddComponent<RefinedButton>();
            var events = new List<string>();
            button.IsHovered.Skip(1).Subscribe(hovered => events.Add(hovered ? "Hover:True" : "Hover:False"));
            button.IsPressed.Skip(1).Subscribe(pressed => events.Add(pressed ? "Press:True" : "Press:False"));

            yield return null;

            var eventData = new PointerEventData(null);
            ((IPointerEnterHandler)button).OnPointerEnter(eventData);
            ((IPointerDownHandler)button).OnPointerDown(eventData);

            button.enabled = false;
            yield return null;

            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False", "Hover:False" }, events);
            Assert.IsFalse(button.IsPressed.CurrentValue);
            Assert.IsFalse(button.IsHovered.CurrentValue);

            button.enabled = true;
            yield return null;

            ((IPointerUpHandler)button).OnPointerUp(eventData);
            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False", "Hover:False" }, events);

            Object.Destroy(gameObject);
        }

        [UnityTest]
        public IEnumerator SelectAndBecomingNonInteractable_UpdatesEventSystemSelection()
        {
            var eventSystemObject = new GameObject("EventSystem");
            eventSystemObject.AddComponent<EventSystem>();
            var gameObject = new GameObject("Button");
            var button = gameObject.AddComponent<RefinedButton>();

            yield return null;

            button.Select();
            Assert.AreEqual(gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsTrue(button.IsFocused.CurrentValue);

            button.IsInteractable = false;
            Assert.AreNotEqual(gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(button.IsFocused.CurrentValue);

            Object.Destroy(gameObject);
            Object.Destroy(eventSystemObject);
        }
    }
}
