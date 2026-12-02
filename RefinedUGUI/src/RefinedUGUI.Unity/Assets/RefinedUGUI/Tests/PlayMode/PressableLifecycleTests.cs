using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class PressableLifecycleTests
    {
        [UnityTest]
        public IEnumerator DisableMidPress_CancelsPressAndExit()
        {
            var gameObject = new GameObject("Button");
            var button = gameObject.AddComponent<RefinedButton>();
            var events = new List<string>();
            button.Pressed.Subscribe(_ => events.Add("Pressed"));
            button.Released.Subscribe(_ => events.Add("Released"));
            button.Clicked.Subscribe(_ => events.Add("Clicked"));
            button.Entered.Subscribe(_ => events.Add("Entered"));
            button.Exited.Subscribe(_ => events.Add("Exited"));

            yield return null;

            var eventData = new PointerEventData(null);
            ((IPointerEnterHandler)button).OnPointerEnter(eventData);
            ((IPointerDownHandler)button).OnPointerDown(eventData);

            button.enabled = false;
            yield return null;

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released", "Exited" }, events);
            Assert.IsFalse(button.IsPressing);
            Assert.IsFalse(button.IsEntering);

            button.enabled = true;
            yield return null;

            ((IPointerUpHandler)button).OnPointerUp(eventData);
            Assert.AreEqual(new[] { "Entered", "Pressed", "Released", "Exited" }, events);

            Object.Destroy(gameObject);
        }

        [UnityTest]
        public IEnumerator BecomingNonInteractable_DeselectsItself()
        {
            var eventSystemObject = new GameObject("EventSystem");
            eventSystemObject.AddComponent<EventSystem>();
            var gameObject = new GameObject("Button");
            var button = gameObject.AddComponent<RefinedButton>();

            yield return null;

            EventSystem.current.SetSelectedGameObject(gameObject);
            Assert.AreEqual(gameObject, EventSystem.current.currentSelectedGameObject);

            button.IsInteractable = false;
            Assert.AreNotEqual(gameObject, EventSystem.current.currentSelectedGameObject);

            Object.Destroy(gameObject);
            Object.Destroy(eventSystemObject);
        }
    }
}
