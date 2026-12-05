using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace UnityKits.Movement.VContainer.Tests
{
    public sealed class MovementVContainerExtensionsTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }

            _created.Clear();
        }

        private CharacterMotor CreateMotor()
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            return obj.AddComponent<CharacterMotor>();
        }

        [Test]
        public void NullArguments_ThrowArgumentNullException()
        {
            var motor = CreateMotor();
            var builder = new ContainerBuilder();
            using var resolver = builder.Build();

            Assert.Throws<ArgumentNullException>(() => ((IContainerBuilder)null).RegisterCharacterMotor(motor));
            Assert.Throws<ArgumentNullException>(() => builder.RegisterCharacterMotor(null));
            Assert.Throws<ArgumentNullException>(() => ((IObjectResolver)null).InjectCharacterMotor(motor));
            Assert.Throws<ArgumentNullException>(() => resolver.InjectCharacterMotor(null));
        }

        [Test]
        public void RegisterCharacterMotor_InjectsTypedLoggerOnBuild()
        {
            var motor = CreateMotor();
            var logger = NullLogger<CharacterMotor>.Instance;
            var builder = new ContainerBuilder();
            builder.RegisterInstance<ILogger<CharacterMotor>>(logger);
            builder.RegisterCharacterMotor(motor);

            using var resolver = builder.Build();

            Assert.That(resolver.Resolve<CharacterMotor>(), Is.SameAs(motor));
            Assert.That(motor.Logger, Is.SameAs(logger));
        }

        [Test]
        public void InjectCharacterMotor_FallsBackToLoggerFactory()
        {
            var motor = CreateMotor();
            var builder = new ContainerBuilder();
            builder.RegisterInstance<ILoggerFactory>(NullLoggerFactory.Instance);

            using var resolver = builder.Build();
            resolver.InjectCharacterMotor(motor);

            Assert.That(motor.Logger, Is.Not.Null);
        }

        [Test]
        public void InjectCharacterMotor_WithoutLoggerRegistration_SetsNullSafely()
        {
            var motor = CreateMotor();
            var builder = new ContainerBuilder();

            using var resolver = builder.Build();
            resolver.InjectCharacterMotor(motor);

            Assert.That(motor.Logger, Is.Null);
        }
    }
}
